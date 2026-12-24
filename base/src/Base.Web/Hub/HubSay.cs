using System.Text;
using Base.Ui;

namespace Base.Web;

/// <summary>A text that names the hub (<c>{name}</c>, encoded like every value). Without a name (the hub is off) it says "central sign-in".</summary>
internal sealed class HubSay(string key, string name, params (string Name, string Value)[] more) : IComponent
{
    public void Write(ref Html h) => h.T(key, [("name", name.Length > 0 ? name : Encoding.UTF8.GetString(h.Texts.Get("hub.title"))), .. more]);
}
