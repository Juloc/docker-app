using Base.Ui;

namespace DockerApp;

/// <summary>A text with sizes in it (<c>{size}</c>, <c>{free}</c>), written in the person's language ("4,2 GB"), and words of the data beside them; a size below 0 is a dash.</summary>
public sealed class SayBytes(string key, (string Name, long Bytes)[] sizes, params (string Name, string Value)[] values) : IComponent
{
    public void Write(ref Html h)
    {
        var all = new (string Name, string Value)[values.Length + sizes.Length];
        values.CopyTo(all, 0);
        for (var i = 0; i < sizes.Length; i++) all[values.Length + i] = (sizes[i].Name, sizes[i].Bytes >= 0 ? Fmt.Bytes(ref h, sizes[i].Bytes) : "–");
        h.T(key, all);
    }
}
