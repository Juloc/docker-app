using System.Buffers;
using System.Globalization;
using System.Text;

namespace Base.Core.Ics;

/// <summary>
/// The one reader of calendar files (iCalendar, RFC 5545): VEVENT with its VALARMs, and the VTIMEZONEs of the file. Pure: bytes or text in, a typed result out. It never throws for bad input (a broken event is left out, counted and named with
/// its line), it keeps to the caller's <see cref="IcsLimits"/>, its time grows in a straight line with the size, it does not recurse, and nothing is fetched.
/// </summary>
public static class IcsReader
{
    /// <param name="text">The file.</param>
    /// <param name="zone">The zone of dates and floating times, and the fallback of a zone name nobody knows.</param>
    /// <param name="limits">Null: the defaults of <see cref="IcsLimits"/>.</param>
    public static IcsCalendar Read(string text, TimeZoneInfo zone, IcsLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(zone);
        limits ??= new IcsLimits();
        if (text.Length > limits.MaxBytes || Encoding.UTF8.GetByteCount(text) > limits.MaxBytes) return TooLarge();
        return new Parser(zone, limits).Run(Encoding.UTF8.GetBytes(text));
    }

    /// <summary>The same from a stream (UTF-8, with or without BOM); no more than the limit and one byte is taken from it.</summary>
    public static async Task<IcsCalendar> ReadAsync(Stream stream, TimeZoneInfo zone, IcsLimits? limits = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(zone);
        limits ??= new IcsLimits();
        using var all = new MemoryStream();
        var buffer = ArrayPool<byte>.Shared.Rent(16 * 1024);
        try
        {
            int n;
            while ((n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (all.Length + n > limits.MaxBytes) return TooLarge();
                all.Write(buffer, 0, n);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
        return new Parser(zone, limits).Run(all.GetBuffer().AsSpan(0, (int)all.Length));
    }

    private static IcsCalendar TooLarge() => new() { Refused = IcsCodes.TooLarge, Problems = [new(IcsCodes.TooLarge, 0)] };

    private readonly record struct Property(string Name, string? TzId, string? Related, bool ThisAndFuture, string Value);

    private sealed class RawEvent(int line)
    {
        public int Line { get; } = line;
        public List<Property> Properties { get; } = [];
        public List<List<Property>> Alarms { get; } = [];
        public int Count { get; set; }
        public string? Broken { get; set; }
    }

    private sealed class RawObservance
    {
        public bool Daylight;
        public string? Start, To, Rule;
    }

    private sealed class Parser(TimeZoneInfo fallback, IcsLimits limits)
    {
        private const int MaxZoneNames = 200, MaxAlarms = 20, MaxCategories = 50, MaxObservances = 500, MinYear = 1900, MaxYear = 2200;
        private readonly List<RawEvent> _events = [];
        private readonly List<IcsProblem> _problems = [];
        private readonly Dictionary<string, (List<IcsZones.Observance> Observances, string? Location)> _fileZones = new(StringComparer.Ordinal);
        private readonly Dictionary<string, TimeZoneInfo?> _zones = new(StringComparer.Ordinal);
        private readonly HashSet<string> _unknown = new(StringComparer.Ordinal);
        private int _skipped;

        private RawEvent? _event;
        private List<Property>? _alarm;
        private RawObservance? _observance;
        private List<IcsZones.Observance>? _zone;
        private string? _zoneId, _zoneLocation, _name, _method;
        private bool _isCalendar;
        private int _other;                                        // depth of components inside an event that are not read

        public IcsCalendar Run(ReadOnlySpan<byte> data)
        {
            if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) data = data[3..];
            var buffer = new ArrayBufferWriter<byte>(1024);
            int position = 0, number = 0, start = 0;
            var tooLong = false;
            var open = false;
            while (position < data.Length)
            {
                var rest = data[position..];
                var end = rest.IndexOf((byte)'\n');
                var line = end < 0 ? rest : rest[..end];
                position += end < 0 ? rest.Length : end + 1;
                number++;
                while (line.Length > 0 && line[^1] == (byte)'\r') line = line[..^1];
                if (open && line.Length > 0 && line[0] is (byte)' ' or (byte)'\t') line = line[1..];          // a folded line goes on: joined as bytes, so a character split by the fold is whole again
                else
                {
                    if (open) Line(buffer.WrittenSpan, start, tooLong);
                    buffer.ResetWrittenCount();
                    tooLong = false;
                    open = true;
                    start = number;
                }
                var room = limits.MaxLineBytes - buffer.WrittenCount;
                if (line.Length > room) { tooLong = true; line = line[..Math.Max(0, room)]; }
                buffer.Write(line);
            }
            if (open) Line(buffer.WrittenSpan, start, tooLong);
            if (_event is not null) Skip(IcsCodes.NotClosed, _event.Line);

            var events = new List<IcsEvent>(Math.Min(_events.Count, limits.MaxEvents));
            foreach (var raw in _events)
            {
                string? code;
                IcsEvent? built = null;
                try { code = Build(raw, out built); }
                catch (ArgumentException) { code = IcsCodes.BadTime; }              // a date at the edge of what .NET can hold
                if (built is not null) events.Add(built);
                else Skip(code ?? IcsCodes.BadTime, raw.Line);
            }
            return new IcsCalendar
            {
                Name = _name, Method = _method, IsCalendar = _isCalendar, Events = events, Skipped = _skipped, Problems = _problems, UnknownZones = [.. _unknown],
            };
        }

        private void Skip(string code, int line)
        {
            _skipped++;
            if (_problems.Count < limits.MaxProblems) _problems.Add(new(code, line));
        }

        private void Line(ReadOnlySpan<byte> bytes, int number, bool tooLong)
        {
            if (bytes.IsEmpty) return;
            var text = Encoding.UTF8.GetString(bytes);
            // the name ends at the first ';' or ':'
            var nameEnd = text.AsSpan().IndexOfAny(';', ':');
            if (tooLong)
            {
                var cut = nameEnd < 0 ? text : text[..nameEnd];
                if (cut.StartsWith("X-", StringComparison.OrdinalIgnoreCase) || cut.Equals("ATTACH", StringComparison.OrdinalIgnoreCase)) return;
                if (_event is not null) _event.Broken ??= IcsCodes.LineTooLong;
                else if (_problems.Count < limits.MaxProblems) _problems.Add(new(IcsCodes.LineTooLong, number));
                return;
            }
            if (nameEnd <= 0) return;
            var name = text[..nameEnd].ToUpperInvariant();
            if (name is "BEGIN" or "END")
            {
                var component = text[(nameEnd + 1)..].Trim().ToUpperInvariant();
                if (name == "BEGIN") Begin(component, number);
                else End(component);
                return;
            }
            if (_other > 0) return;
            if (_alarm is not null)
            {
                if (name is "TRIGGER" or "ACTION" && _alarm.Count < 4 && Parse(text, name, nameEnd) is { } a) _alarm.Add(a);
            }
            else if (_event is not null)
            {
                if (name is not ("UID" or "SEQUENCE" or "SUMMARY" or "DESCRIPTION" or "LOCATION" or "URL" or "DTSTART" or "DTEND" or "DURATION" or "STATUS" or "TRANSP" or "CLASS" or "CATEGORIES"
                    or "RRULE" or "EXDATE" or "RDATE" or "RECURRENCE-ID" or "LAST-MODIFIED")) return;
                if (++_event.Count > limits.MaxPropertiesPerEvent) { _event.Broken ??= IcsCodes.TooManyProperties; return; }
                if (Parse(text, name, nameEnd) is { } p) _event.Properties.Add(p);
            }
            else if (_observance is not null)
            {
                if (Parse(text, name, nameEnd) is not { } p) return;
                if (name == "DTSTART") _observance.Start = p.Value;
                else if (name == "TZOFFSETTO") _observance.To = p.Value;
                else if (name == "RRULE") _observance.Rule = p.Value;
            }
            else if (_zone is not null)
            {
                if (Parse(text, name, nameEnd) is not { } p) return;
                if (name == "TZID") _zoneId = IcsText.Unescape(p.Value).Trim();
                else if (name == "X-LIC-LOCATION") _zoneLocation = p.Value.Trim();
            }
            else if (name is "X-WR-CALNAME" or "NAME" or "METHOD")
            {
                if (Parse(text, name, nameEnd) is not { } p) return;
                if (name == "METHOD") _method = IcsText.Clean(p.Value, 40).ToUpperInvariant();
                else if (_name is null && IcsText.Clean(IcsText.Unescape(p.Value), limits.MaxTitleLength) is { Length: > 0 } n) _name = n;
            }
        }

        private void Begin(string component, int number)
        {
            if (component == "VEVENT")
            {
                if (_event is not null) Skip(IcsCodes.NotClosed, _event.Line);
                _alarm = null;
                _other = 0;
                if (_events.Count >= limits.MaxEvents) { Skip(IcsCodes.TooManyEvents, number); _event = null; _other = 1; return; }
                _event = new RawEvent(number);
            }
            else if (_other > 0) _other++;
            else if (_event is not null)
            {
                if (component == "VALARM" && _alarm is null) _alarm = [];
                else _other++;
            }
            else if (component == "VCALENDAR") _isCalendar = true;
            else if (component == "VTIMEZONE") { _zone = []; _zoneId = _zoneLocation = null; }
            else if (component is "STANDARD" or "DAYLIGHT" && _zone is not null) _observance = new RawObservance { Daylight = component == "DAYLIGHT" };
        }

        private void End(string component)
        {
            if (component == "VEVENT")
            {
                _alarm = null;
                _other = 0;
                if (_event is null) return;
                _events.Add(_event);
                _event = null;
            }
            else if (_other > 0) _other--;
            else if (component == "VALARM" && _alarm is not null)
            {
                if (_event is not null && _event.Alarms.Count < MaxAlarms) _event.Alarms.Add(_alarm);
                _alarm = null;
            }
            else if (component is "STANDARD" or "DAYLIGHT" && _observance is { } o)
            {
                if (_zone is { Count: < MaxObservances } && o.Start is not null && IcsValues.TryDateOrTime(o.Start, out var start, out _, out _) && TryOffset(o.To, out var offset))
                    _zone.Add(new(o.Daylight, start, offset, IcsRule.Parse(o.Rule)));
                _observance = null;
            }
            else if (component == "VTIMEZONE" && _zone is not null)
            {
                if (_zoneId is { Length: > 0 and <= 128 } && _fileZones.Count < MaxZoneNames) _fileZones[_zoneId] = (_zone, _zoneLocation);
                _zone = null;
                _observance = null;
            }
        }

        private static bool TryOffset(string? v, out TimeSpan offset)
        {
            offset = default;
            if (v is null || v.Length is not (5 or 7) || v[0] is not ('+' or '-') || !int.TryParse(v.AsSpan(1, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var hm)) return false;
            if (hm % 100 > 59 || hm > 1400) return false;
            offset = new TimeSpan(hm / 100, hm % 100, 0);
            if (v[0] == '-') offset = -offset;
            return true;
        }

        /// <summary>The parameters and the value of a line: the first colon outside quotes ends the parameters.</summary>
        private static Property? Parse(string line, string name, int nameEnd)
        {
            string? tzid = null, related = null;
            var future = false;
            var i = nameEnd;
            while (i < line.Length && line[i] == ';')
            {
                var from = ++i;
                var quoted = false;
                while (i < line.Length && (quoted || line[i] is not (';' or ':')))
                {
                    if (line[i] == '"') quoted = !quoted;
                    i++;
                }
                var parameter = line.AsSpan(from, i - from);
                var eq = parameter.IndexOf('=');
                if (eq <= 0) continue;
                var key = parameter[..eq];
                var value = parameter[(eq + 1)..].Trim('"');
                if (key.Equals("TZID", StringComparison.OrdinalIgnoreCase)) tzid = value.ToString();
                else if (key.Equals("RELATED", StringComparison.OrdinalIgnoreCase)) related = value.ToString().ToUpperInvariant();
                else if (key.Equals("RANGE", StringComparison.OrdinalIgnoreCase)) future = value.Equals("THISANDFUTURE", StringComparison.OrdinalIgnoreCase);
            }
            return i < line.Length && line[i] == ':' ? new Property(name, tzid, related, future, line[(i + 1)..]) : null;
        }

        private TimeZoneInfo? Zone(string tzid)
        {
            if (_zones.TryGetValue(tzid, out var known)) return known;
            if (_zones.Count >= MaxZoneNames) return null;
            var zone = IcsZones.Find(tzid);
            if (zone is null && _fileZones.TryGetValue(tzid, out var own))
                zone = IcsZones.Find(own.Location) ?? IcsZones.FromObservances(tzid, own.Observances);
            return _zones[tzid] = zone;
        }

        private IcsTime? Time(string value, string? tzid)
        {
            if (!IcsValues.TryDateOrTime(value.AsSpan().Trim(), out var local, out var isDate, out var isUtc) || local.Year is < MinYear or > MaxYear) return null;
            if (isDate) return IcsTime.Date(DateOnly.FromDateTime(local), fallback);
            if (isUtc) return IcsTime.Utc(new DateTimeOffset(local, TimeSpan.Zero));
            if (tzid is null) return IcsTime.Floating(local, fallback);
            if (Zone(tzid) is { } zone) return IcsTime.Zoned(local, zone);
            if (_unknown.Count < MaxZoneNames) _unknown.Add(IcsText.Clean(tzid, 128));
            return IcsTime.Unknown(local, fallback);
        }

        private List<IcsTime> Times(RawEvent raw, string name)
        {
            var list = new List<IcsTime>();
            foreach (var p in raw.Properties)
            {
                if (p.Name != name) continue;
                foreach (var range in p.Value.AsSpan().Split(','))
                {
                    if (list.Count >= limits.MaxDates) return list;
                    var v = p.Value[range];
                    var slash = v.IndexOf('/');                   // RDATE;VALUE=PERIOD: the start counts
                    if (Time(slash < 0 ? v : v[..slash], p.TzId) is { } t) list.Add(t);
                }
            }
            return list;
        }

        /// <returns>Null when the event was built, else why not.</returns>
        private string? Build(RawEvent raw, out IcsEvent? built)
        {
            built = null;
            if (raw.Broken is not null) return raw.Broken;
            Property? First(string name)
            {
                foreach (var p in raw.Properties)
                    if (p.Name == name) return p;
                return null;
            }
            string? Text(string name, int max, bool lines = false) => First(name) is { } p && IcsText.Clean(IcsText.Unescape(p.Value), max, lines) is { Length: > 0 } t ? t : null;

            var uid = First("UID") is { } u ? IcsText.Clean(IcsText.Unescape(u.Value), int.MaxValue) : "";
            if (uid.Length > 500) return IcsCodes.BadUid;

            var status = First("STATUS")?.Value.Trim().ToUpperInvariant() switch
            {
                "CANCELLED" => IcsStatus.Cancelled, "TENTATIVE" => IcsStatus.Tentative, "CONFIRMED" => IcsStatus.Confirmed, _ => IcsStatus.None,
            };
            IcsTime? recurrence = null;
            var future = false;
            if (First("RECURRENCE-ID") is { } rid)
            {
                recurrence = Time(rid.Value, rid.TzId);
                if (recurrence is null) return IcsCodes.BadTime;
                future = rid.ThisAndFuture;
            }
            IcsTime? start;
            if (First("DTSTART") is { } s) { start = Time(s.Value, s.TzId); if (start is null) return IcsCodes.BadTime; }
            else if (status == IcsStatus.Cancelled && recurrence is not null) start = recurrence;          // a removed date of a series may name only itself
            else return IcsCodes.NoStart;

            var allDay = start.Kind == IcsTimeKind.Date;
            IcsTime end;
            if (First("DTEND") is { } e)
            {
                if (Time(e.Value, e.TzId) is not { } given) return IcsCodes.BadTime;
                if (allDay) end = IcsTime.Date(DateOnly.FromDateTime(given.Local), fallback);
                else if (given.Kind == IcsTimeKind.Date) return IcsCodes.BadTime;
                else end = given;
            }
            else if (First("DURATION") is { } d)
            {
                if (!IcsValues.TryDuration(d.Value.Trim(), out var days, out var time)) return IcsCodes.BadTime;
                end = After(start, days, time);
            }
            else end = allDay ? After(start, 1, default) : start;
            if (allDay && end.Local <= start.Local) end = After(start, 1, default);
            else if (!allDay && end.ToInstant() < start.ToInstant()) end = start;
            if (end.Local.Year > MaxYear + 1) return IcsCodes.BadTime;

            IcsRule? rule = null;
            if (First("RRULE") is { } r && (rule = IcsRule.Parse(r.Value)) is null) return IcsCodes.BadRule;

            var categories = new List<string>();
            foreach (var p in raw.Properties)
                if (p.Name == "CATEGORIES") Split(p.Value, categories);

            DateTimeOffset? modified = First("LAST-MODIFIED") is { } m && IcsValues.TryDateOrTime(m.Value.Trim(), out var changed, out _, out _) ? new DateTimeOffset(changed, TimeSpan.Zero) : null;

            built = new IcsEvent
            {
                Uid = uid,
                Sequence = First("SEQUENCE") is { } q && int.TryParse(q.Value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var seq) ? seq : 0,
                Summary = Text("SUMMARY", limits.MaxTitleLength) ?? "",
                Description = Text("DESCRIPTION", limits.MaxTextLength, lines: true),
                Location = Text("LOCATION", limits.MaxTitleLength),
                Url = First("URL") is { } url && IcsText.Clean(url.Value, limits.MaxTextLength) is { Length: > 0 } link ? link : null,
                Start = start,
                End = end,
                Status = status,
                Free = string.Equals(First("TRANSP")?.Value.Trim(), "TRANSPARENT", StringComparison.OrdinalIgnoreCase),
                Class = First("CLASS")?.Value.Trim().ToUpperInvariant() switch
                {
                    null => IcsClass.None, "PUBLIC" => IcsClass.Public, "CONFIDENTIAL" => IcsClass.Confidential, _ => IcsClass.Private,
                },
                Categories = categories,
                Rule = rule,
                ExDates = Times(raw, "EXDATE"),
                RDates = Times(raw, "RDATE"),
                RecurrenceId = recurrence,
                ThisAndFuture = future,
                AlarmMinutes = Alarms(raw, start, end),
                LastModified = modified,
            };
            return null;
        }

        /// <summary>Days are calendar days (the wall-clock time stays), the rest is exact time (RFC 5545 3.3.6).</summary>
        private static IcsTime After(IcsTime start, int days, TimeSpan time)
        {
            var local = start.Local.AddDays(days);
            if (start.Kind == IcsTimeKind.Date) return IcsTime.Date(DateOnly.FromDateTime(local.Add(time)), start.Zone);
            var moved = Same(start, local);
            if (time == TimeSpan.Zero) return moved;
            return Same(start, TimeZoneInfo.ConvertTime(moved.ToInstant().Add(time), start.Zone).DateTime);
        }

        private static IcsTime Same(IcsTime like, DateTime local) => like.Kind switch
        {
            IcsTimeKind.Utc => IcsTime.Utc(new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), TimeSpan.Zero)),
            IcsTimeKind.Floating => IcsTime.Floating(local, like.Zone),
            _ => like.ZoneUnknown ? IcsTime.Unknown(local, like.Zone) : IcsTime.Zoned(local, like.Zone),
        };

        private void Split(string value, List<string> into)
        {
            var from = 0;
            for (var i = 0; i <= value.Length && into.Count < MaxCategories; i++)
            {
                if (i < value.Length && value[i] == '\\') { i++; continue; }
                if (i < value.Length && value[i] != ',') continue;
                if (IcsText.Clean(IcsText.Unescape(value[from..Math.Min(i, value.Length)]), limits.MaxTitleLength) is { Length: > 0 } c) into.Add(c);
                from = i + 1;
            }
        }

        private static List<int> Alarms(RawEvent raw, IcsTime start, IcsTime end)
        {
            const long MaxMinutes = 2 * 366 * 24 * 60;
            var list = new List<int>();
            foreach (var alarm in raw.Alarms)
            {
                Property? trigger = null;
                var none = false;
                foreach (var p in alarm)
                {
                    if (p.Name == "TRIGGER") trigger = p;
                    else if (p.Value.Trim().Equals("NONE", StringComparison.OrdinalIgnoreCase)) none = true;          // Apple's "no alarm"
                }
                if (none || trigger is not { } t) continue;
                double minutes;
                var v = t.Value.Trim();
                if (IcsValues.TryDuration(v, out var days, out var time))
                {
                    minutes = -(days * 1440.0 + time.TotalMinutes);
                    if (t.Related == "END") minutes -= (end.ToInstant() - start.ToInstant()).TotalMinutes;
                }
                else if (IcsValues.TryDateOrTime(v, out var at, out var isDate, out var isUtc) && !isDate && isUtc) minutes = (start.ToInstant() - new DateTimeOffset(at, TimeSpan.Zero)).TotalMinutes;
                else continue;
                var whole = (long)Math.Round(minutes);
                if (Math.Abs(whole) <= MaxMinutes && !list.Contains((int)whole)) list.Add((int)whole);
            }
            return list;
        }
    }
}
