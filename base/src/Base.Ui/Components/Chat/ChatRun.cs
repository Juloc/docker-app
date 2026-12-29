using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// One answer while it is being made. The app's engine (which runs apart from any request, so leaving the page ends nothing) pushes into it: words (<see cref="Write"/>), steps, notes, blocks, and its end (<see cref="Done"/>,
/// <see cref="Fail"/>, <see cref="Stop"/>). Every reader follows it (<see cref="Follow"/>) and gets the markup of the server: what changed since the number it last saw, so a reader that lost the connection or loaded the page again
/// takes up where it was, with no word missing and none twice. It lives in memory only; the app stores the answer (<see cref="Markdown"/>, <see cref="State"/>) when it ends.
/// <para>The events: <c>start {n:0,question}</c>, then <c>text</c>, <c>tool</c>, <c>notice</c> or <c>approval</c> (the kind of the newest change) <c>{n,keep,html,state:"running"}</c>, and at the end <c>done</c> or <c>error</c>
/// <c>{n,keep,html,state:"done"|"stopped"|"failed"}</c>: keep the first <c>keep</c> elements of the answer and put <c>html</c> in place of the rest. <c>css</c> and <c>js</c> name the files a block needs.</para>
/// </summary>
public sealed class ChatRun : IDisposable
{
    public const int MaxText = 200_000, MaxParts = 200;

    private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(50);

    private enum Kind { Text, Tool, Notice, Approval, Block }

    private sealed class Segment(Kind kind)
    {
        public readonly Kind Kind = kind;
        public StringBuilder? Words;
        public string? Key;
        public string Line = "";
        public ChatStepState State;
        public IComponent? Component;
        public List<byte[]>? Made;
    }

    private readonly record struct Shown(byte[] Html, long Changed, Kind Kind);

    private readonly Lock _gate = new();
    private readonly List<Segment> _parts = [];
    private readonly TextSet _texts;
    private readonly Assets? _assets;
    private readonly IconSet _icons;
    private readonly TimeZoneInfo _zone;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _stop = new();
    private readonly PageUses _uses = new();
    private List<Shown> _shown = [];
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _seq;
    private bool _dirty = true;
    private int _length;
    private string? _failed;
    private DateTimeOffset _ended;

    /// <param name="question">The id of the question that is answered (<see cref="ChatAsk.IsId"/>).</param>
    /// <param name="texts">The words of the person's language.</param>
    public ChatRun(string question, TextSet texts, Assets? assets = null, bool filledIcons = false, TimeZoneInfo? zone = null, TimeProvider? clock = null)
    {
        if (!ChatAsk.IsId(question)) throw new ArgumentException("A question's id is 8 to 64 letters, digits and dashes.", nameof(question));
        Question = question;
        _texts = texts;
        _assets = assets;
        _icons = assets is null ? IconSet.Default : new IconSet(assets.Url("icons.svg"), filledIcons, assets.Url);
        _zone = zone ?? TimeZoneInfo.Utc;
        _clock = clock ?? TimeProvider.System;
        Started = _clock.GetUtcNow();
    }

    public string Question { get; }

    public DateTimeOffset Started { get; }

    /// <summary>The finished answer offers "again", as <see cref="ChatMessage.CanAgain"/> does for the stored one.</summary>
    public bool CanAgain { get; init; }

    /// <summary>When it ended; the start while it runs.</summary>
    public DateTimeOffset Ended { get { lock (_gate) return State == ChatState.Running ? Started : _ended; } }

    public ChatState State { get; private set; } = ChatState.Running;

    /// <summary>Cancelled when the person presses stop: the app gives it to its call of the model.</summary>
    public CancellationToken Stopped => _stop.Token;

    /// <summary>The words of the answer so far, as the app stores them.</summary>
    public string Markdown
    {
        get { lock (_gate) return string.Join("\n\n", _parts.Where(p => p.Kind == Kind.Text).Select(p => p.Words!.ToString())); }
    }

    /// <summary>More words of the answer.</summary>
    public void Write(string words) => Change(() =>
    {
        if (_length >= MaxText || words.Length == 0) return false;
        var part = _parts.Count > 0 && _parts[^1].Kind == Kind.Text ? _parts[^1] : Add(new Segment(Kind.Text) { Words = new StringBuilder() });
        if (part is null) return false;
        part.Words!.Append(words);
        part.Made = null;
        _length += words.Length;
        return true;
    });

    /// <summary>A step by its key (one call of a tool): the same key later changes the same line.</summary>
    public void Step(string key, string words, ChatStepState state = ChatStepState.Running) => Change(() =>
    {
        var part = _parts.LastOrDefault(p => p.Key == key) ?? Add(new Segment(Kind.Tool) { Key = key });
        if (part is null) return false;
        part.Line = words; part.State = state; part.Made = null;
        return true;
    });

    public void Note(string words) => Change(() => Add(new Segment(Kind.Notice) { Line = words }) is not null);

    /// <summary>A write waits for the person's yes elsewhere; the words say where.</summary>
    public void Approval(string words) => Change(() => Add(new Segment(Kind.Approval) { Line = words }) is not null);

    /// <summary>A block inside the answer (<see cref="ChatFigure"/>, <see cref="ChatRows"/>, <see cref="ChatChart"/>, <see cref="ChatSource"/> or a component of the app) at this place.</summary>
    public void Add(IComponent block)
    {
        if (block is ChatText text) { Write(text.Source); return; }
        Change(() => Add(new Segment(Kind.Block) { Component = block }) is not null);
    }

    public void Done() => End(ChatState.Done, null);

    /// <summary>The answer failed; <paramref name="words"/> say why in the person's language (null: the base's sentence). What was written stays.</summary>
    public void Fail(string? words = null) => End(ChatState.Failed, words);

    /// <summary>The person stopped it: what was written stays, and it says so once. Words that come later are not taken.</summary>
    public void Stop()
    {
        End(ChatState.Stopped, null);
        _stop.Cancel();
    }

    private void End(ChatState state, string? words) => Change(() =>
    {
        State = state; _failed = words; _ended = _clock.GetUtcNow();
        foreach (var p in _parts) if (p.Kind == Kind.Text) p.Made = null;          // the last text is shown whole now
        return true;
    });

    private Segment? Add(Segment part)
    {
        if (_parts.Count >= MaxParts) return null;
        if (_parts.Count > 0) _parts[^1].Made = null;          // a text that is followed by something is complete
        _parts.Add(part);
        return part;
    }

    private void Change(Func<bool> change)
    {
        TaskCompletionSource signal;
        lock (_gate)
        {
            if (State != ChatState.Running || !change()) return;
            _dirty = true;
            signal = _changed;
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        signal.TrySetResult();
    }

    /// <summary>The files the blocks need beyond the chat's own.</summary>
    internal IReadOnlyList<string> Files { get { lock (_gate) { Render(); return [.. _uses.Files]; } } }

    /// <summary>The answer as it stands, one element per entry, and its number.</summary>
    internal IReadOnlyList<byte[]> Snapshot(out long seq)
    {
        lock (_gate) { Render(); seq = _seq; return [.. _shown.Select(s => s.Html)]; }
    }

    // under the lock: the blocks as they are now, and for each the number at which it last changed
    private void Render()
    {
        if (!_dirty) return;
        _dirty = false;
        var now = new List<(byte[] Html, Kind Kind)>(_shown.Count + 2);
        for (var i = 0; i < _parts.Count; i++)
        {
            var part = _parts[i];
            part.Made ??= Paint(part, running: State == ChatState.Running && i == _parts.Count - 1);
            foreach (var html in part.Made) now.Add((html, part.Kind));
        }
        if (State != ChatState.Running)
        {
            var source = string.Join("\n\n", _parts.Where(p => p.Kind == Kind.Text).Select(p => p.Words!.ToString()));
            if (State == ChatState.Stopped) now.Add((One(static (ref Html h) => ChatTail.Stopped(ref h)), Kind.Notice));
            if (State == ChatState.Failed) now.Add((One((ref Html h) => ChatTail.Failed(ref h, _failed, Question)), Kind.Notice));
            if (State != ChatState.Failed || source.Length > 0) now.Add((One((ref Html h) => ChatTail.Under(ref h, State, Question, _ended, source, CanAgain)), Kind.Text));
        }
        var next = new List<Shown>(now.Count);
        var differs = now.Count != _shown.Count;
        for (var i = 0; i < now.Count; i++)
        {
            var same = i < _shown.Count && now[i].Html.AsSpan().SequenceEqual(_shown[i].Html);
            differs |= !same;
            next.Add(new Shown(now[i].Html, same ? _shown[i].Changed : _seq + 1, now[i].Kind));
        }
        _shown = next;
        if (differs || _seq == 0 || State != ChatState.Running) _seq++;
    }

    private List<byte[]> Paint(Segment part, bool running)
    {
        var made = new List<byte[]>();
        switch (part.Kind)
        {
            case Kind.Text:
                var words = part.Words!.ToString();
                var lines = ChatMarkdown.Lines(running ? ChatMarkdown.Tidy(words) : words);
                for (var i = 0; i < lines.Length;)
                {
                    if (lines[i].AsSpan().Trim().Length == 0) { i++; continue; }
                    var at = i;
                    var next = 0;
                    made.Add(One((ref Html h) => next = ChatMarkdown.Block(ref h, lines, at, 0)));
                    i = next;
                }
                break;
            case Kind.Tool: made.Add(One((ref Html h) => ChatView.Part(ref h, new ChatStep(part.Line, part.State)))); break;
            case Kind.Notice: made.Add(One((ref Html h) => ChatView.Part(ref h, new ChatNote(part.Line)))); break;
            case Kind.Approval: made.Add(One((ref Html h) => ChatView.Part(ref h, new ChatNote(part.Line) { Waits = true }))); break;
            default: made.Add(One((ref Html h) => ChatView.Part(ref h, part.Component!))); break;
        }
        return made;
    }

    private delegate void Writing(ref Html h);

    private byte[] One(Writing write)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        var h = new Html(buffer, _texts, null, _icons, _uses, new FormatContext(_zone, _clock.GetUtcNow()));
        write(ref h);
        _assets?.Parts.Add(buffer.WrittenSpan, _uses);
        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>The stream of this answer for a service (<c>[ServiceEndpoint(..., Stream = true)]</c>): from the start, or what changed after the number <paramref name="after"/>.</summary>
    public EventStream<SseEvent> Stream(long after = 0) => new(Follow(after)) { SendDone = false };

    public async IAsyncEnumerable<SseEvent> Follow(long after = 0, [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (after <= 0) yield return Start();
        var have = Math.Max(0, after);
        while (true)
        {
            SseEvent? send = null;
            Task changed;
            bool ended;
            lock (_gate)
            {
                Render();
                if (have > _seq) have = 0;          // a number this run never gave: everything again
                changed = _changed.Task;
                ended = State != ChatState.Running;
                if (_seq > have || ended) send = Event(have);
                have = _seq;
            }
            if (send is { } e) yield return e;
            if (ended) yield break;
            await changed.WaitAsync(ct);
            await Task.Delay(Pace, ct);          // words that come in a burst go out as one event
        }
    }

    private SseEvent Start()
    {
        var buffer = new ArrayBufferWriter<byte>(64);
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject(); json.WriteNumber("n", 0); json.WriteString("question", Question); json.WriteEndObject();
        }
        return new SseEvent("start", Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    private SseEvent Event(long after)
    {
        var keep = 0;
        while (keep < _shown.Count && _shown[keep].Changed <= after) keep++;
        var newest = Kind.Text;
        var html = new ArrayBufferWriter<byte>(256);
        var at = 0L;
        for (var i = keep; i < _shown.Count; i++)
        {
            html.Write(_shown[i].Html);
            if (_shown[i].Changed >= at) { at = _shown[i].Changed; newest = _shown[i].Kind; }
        }
        var buffer = new ArrayBufferWriter<byte>(html.WrittenCount + 128);
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteNumber("n", _seq);
            json.WriteNumber("keep", keep);
            json.WriteString("html", html.WrittenSpan);
            json.WriteString("state", State switch { ChatState.Running => "running", ChatState.Stopped => "stopped", ChatState.Failed => "failed", _ => "done" });
            if (_assets is not null && _uses.Files.Count > 0)
            {
                foreach (var (name, end) in new[] { ("css", ".css"), ("js", ".js") })
                {
                    json.WriteStartArray(name);
                    foreach (var file in _uses.Files) if (file.EndsWith(end, StringComparison.Ordinal)) json.WriteStringValue(_assets.Url(file));
                    json.WriteEndArray();
                }
            }
            json.WriteEndObject();
        }
        var kind = State switch
        {
            ChatState.Running => newest switch { Kind.Tool => "tool", Kind.Notice => "notice", Kind.Approval => "approval", _ => "text" },
            ChatState.Failed => "error",
            _ => "done",
        };
        return new SseEvent(kind, Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    public void Dispose() => _stop.Dispose();
}
