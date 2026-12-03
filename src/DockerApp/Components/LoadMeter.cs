using Base.Ui;

namespace DockerApp;

/// <summary>What a <see cref="LoadMeter"/> says in words.</summary>
public enum LoadKind
{
    /// <summary>"12 %".</summary>
    Percent,
    /// <summary>"512 MB": the amount, against the whole machine for the bar.</summary>
    Amount,
    /// <summary>"212 of 512 MB".</summary>
    AmountOf,
    /// <summary>"in 0.4 · out 0.8 MB/s" (two rates).</summary>
    Traffic,
    /// <summary>"read 1.1 · write 3.4 MB/s".</summary>
    Disk,
    /// <summary>"1.2 MB/s" (one rate).</summary>
    Rate,
}

/// <summary>
/// One line of load: a label, the value in words and a bar (the base's <see cref="Meter"/>). The words are made when the line is written, in the language of the request (numbers with the language's decimal sign). The bar turns warm from 75 per cent and
/// red from 90. A rate has no natural top, so its bar is the share of 10 MB/s; the words say the real number.
/// </summary>
public sealed class LoadMeter : IComponent
{
    private const double RateTop = 10 * 1024 * 1024;

    private readonly string _label;
    private readonly LoadKind _kind;
    private readonly double _a, _b, _total;

    private LoadMeter(string label, LoadKind kind, double a, double b, double total) { _label = label; _kind = kind; _a = a; _b = b; _total = total; }

    public static LoadMeter Percent(string labelKey, double percent) => new(labelKey, LoadKind.Percent, percent, 0, 0);
    public static LoadMeter Amount(string labelKey, long bytes, long total) => new(labelKey, LoadKind.Amount, bytes, 0, total);
    public static LoadMeter AmountOf(string labelKey, long bytes, long total) => new(labelKey, LoadKind.AmountOf, bytes, 0, total);
    public static LoadMeter Traffic(string labelKey, double bytesIn, double bytesOut) => new(labelKey, LoadKind.Traffic, bytesIn, bytesOut, 0);
    public static LoadMeter Disk(string labelKey, double read, double write) => new(labelKey, LoadKind.Disk, read, write, 0);
    public static LoadMeter Rate(string labelKey, double bytes) => new(labelKey, LoadKind.Rate, bytes, 0, 0);

    private static string Num(ref Html h, double value, int decimals)
    {
        Span<char> b = stackalloc char[Format.BufferSize];
        return new string(b[..Format.Number(b, value, decimals, h.Texts.Format)]);
    }

    private static string Mb(ref Html h, double bytes) => Num(ref h, bytes / (1024 * 1024), bytes < 10L * 1024 * 1024 ? 1 : 0);

    public void Write(ref Html h)
    {
        double share;
        string words;
        switch (_kind)
        {
            case LoadKind.Percent:
                share = _a;
                words = Num(ref h, _a, 0) + " %";
                break;
            case LoadKind.Amount:
                share = _total > 0 ? 100 * _a / _total : 0;
                words = Mb(ref h, _a) + " MB";
                break;
            case LoadKind.AmountOf:
                share = _total > 0 ? 100 * _a / _total : 0;
                words = Mb(ref h, _a) + " " + h.Plain("load.of") + " " + Mb(ref h, _total) + " MB";
                break;
            case LoadKind.Traffic:
                share = 100 * Math.Max(_a, _b) / RateTop;
                words = h.Plain("load.in") + " " + Num(ref h, _a / (1024 * 1024), 1) + " · " + h.Plain("load.out") + " " + Num(ref h, _b / (1024 * 1024), 1) + " MB/s";
                break;
            case LoadKind.Disk:
                share = 100 * Math.Max(_a, _b) / RateTop;
                words = h.Plain("load.read") + " " + Num(ref h, _a / (1024 * 1024), 1) + " · " + h.Plain("load.write") + " " + Num(ref h, _b / (1024 * 1024), 1) + " MB/s";
                break;
            default:
                share = 100 * _a / RateTop;
                words = Num(ref h, _a / (1024 * 1024), 1) + " MB/s";
                break;
        }
        share = Math.Clamp(share, 0, 100);
        new Meter(Math.Round(share), 100) { LabelKey = _label, Text = words, Tone = share >= 90 ? "danger" : share >= 75 ? "warn" : "" }.Write(ref h);
    }
}
