using System.Text.RegularExpressions;

namespace DockerApp.Stacks;

/// <summary>
/// How far a <c>docker compose pull</c> is, from its own lines (decision 238): the layers it named, each by the last word said of it; without layer lines the services that said <c>Pulled</c>. The value never goes down, although a layer that is named
/// late would lower the share. A line it does not know says nothing.
/// </summary>
public sealed partial class PullProgress
{
    [GeneratedRegex(@"^\s*([0-9a-f]{12}) +(Pulling fs layer|Waiting|Downloading|Verifying Checksum|Download complete|Extracting|Pull complete|Already exists)\b")] private static partial Regex Layer();
    [GeneratedRegex(@"^\s*(?:Image |Service )?(\S+) +(Pulling|Pulled|Skipped)\s*$")] private static partial Regex Service();

    private readonly Dictionary<string, double> _layers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _services = new(StringComparer.Ordinal);
    private double _value;

    public double Value { get { lock (_layers) return _value; } }

    public void Line(string line)
    {
        lock (_layers)
        {
            if (Layer().Match(line) is { Success: true } l)
            {
                _layers[l.Groups[1].Value] = l.Groups[2].Value switch { "Pull complete" or "Already exists" => 1, "Extracting" => 0.8, "Download complete" or "Verifying Checksum" => 0.6, "Downloading" => 0.3, _ => 0 };
            }
            else if (Service().Match(line) is { Success: true } s) _services[s.Groups[1].Value] = s.Groups[2].Value != "Pulling";
            else return;
            var now = _layers.Count > 0 ? _layers.Values.Average() : _services.Count(x => x.Value) / (double)_services.Count;
            _value = Math.Max(_value, now);
        }
    }
}
