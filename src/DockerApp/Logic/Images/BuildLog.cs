using System.Text;
using System.Text.RegularExpressions;
using DockerApp.Stacks;

namespace DockerApp.Images;

/// <summary>
/// The log of one build (decision 208): the builder's output cut into lines, secrets hidden (<see cref="SecretMask"/>, with the values the Dockerfile itself gives to secret-looking names, and every line of a private key), each line cut to <see cref="MaxLine"/>
/// and only the newest <see cref="MaxLines"/> kept. The steps of our own <c>LABEL</c> lines are left out and the step numbers are the ones of the person's Dockerfile.
/// </summary>
public sealed partial class BuildLog(TimeProvider time)
{
    public const int MaxLines = 400, MaxLine = 500;

    [GeneratedRegex(@"^Step (?<n>[0-9]{1,5})/[0-9]{1,5} : (?<t>.*)$")] private static partial Regex StepLine();
    // the engine colours what a step writes to its error output, and tools print their own codes
    [GeneratedRegex(@"\x1b\[[0-9;?]*[ -/]*[@-~]|[\x00-\x08\x0b-\x1f\x7f]")] private static partial Regex Control();

    private readonly object _gate = new();
    private readonly Queue<BuildLine> _lines = new();
    private readonly StringBuilder _partial = new();
    private SecretMask _mask = SecretMask.Shapes;
    private IReadOnlyList<int> _labels = [];
    private int _steps, _dropped;
    private bool _hidden, _key;

    /// <summary>Called for each kept line (the live log of the build's page).</summary>
    public Action<BuildLine>? Added { get; set; }

    public int? Step { get; private set; }
    public int? Steps => _steps > 0 ? _steps : null;
    public string? Instruction { get; private set; }

    public void Of(DockerfileRead read, string dockerfile)
    {
        lock (_gate)
        {
            _mask = new SecretMask(SecretMask.ComposeSecretValues(dockerfile));
            (_labels, _steps) = (read.LabelSteps, read.Steps);
        }
    }

    public (IReadOnlyList<BuildLine> Lines, int Dropped) Snapshot()
    {
        lock (_gate) return ([.. _lines], _dropped);
    }

    public void Add(string text, bool error = false)
    {
        lock (_gate) Keep(text, error);
    }

    /// <summary>A piece of the builder's output; true when a new step of the Dockerfile began.</summary>
    public bool Feed(string piece)
    {
        var stepped = false;
        lock (_gate)
        {
            foreach (var c in piece)
            {
                if (c == '\n') stepped |= Line();
                else if (c != '\r' && _partial.Length < MaxLine * 4) _partial.Append(c);
            }
        }
        return stepped;
    }

    /// <summary>What has no line break yet becomes a line.</summary>
    public void Flush()
    {
        lock (_gate) if (_partial.Length > 0) Line();
    }

    private bool Line()
    {
        var text = Control().Replace(_partial.ToString(), "");
        _partial.Clear();
        if (StepLine().Match(text) is { Success: true } m)
        {
            var n = int.Parse(m.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
            _hidden = _labels.Contains(n);
            if (_hidden) return false;
            Step = n - _labels.Count(l => l < n);
            Keep("Step " + Step + "/" + _steps + " : " + m.Groups["t"].Value, false);
            Instruction = _lines.Last().Text is var shown && shown.IndexOf(" : ", StringComparison.Ordinal) is >= 0 and var at ? shown[(at + 3)..Math.Min(shown.Length, at + 103)] : null;
            return true;
        }
        if (text.Length == 0 || _hidden && !text.StartsWith("Successfully", StringComparison.Ordinal)) return false;
        Keep(text, false);
        return false;
    }

    // masked whole first, cut after: a secret across the cut is still seen
    private void Keep(string text, bool error)
    {
        text = Control().Replace(text, "");
        var begins = text.Contains("PRIVATE KEY-----", StringComparison.Ordinal) && text.Contains("-----BEGIN", StringComparison.Ordinal);
        var ends = text.Contains("-----END", StringComparison.Ordinal);
        var shown = _key || begins ? SecretMask.Stars : _mask.Apply(text).Text;
        _key = (_key || begins) && !ends;
        if (shown.Length > MaxLine) shown = shown[..MaxLine];
        var line = new BuildLine(time.GetUtcNow(), error, shown);
        _lines.Enqueue(line);
        Added?.Invoke(line);
        while (_lines.Count > MaxLines) { _lines.Dequeue(); _dropped++; }
    }
}
