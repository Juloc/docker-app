namespace Base.Ui;

/// <summary>One thing that can be chosen: the value the composer sends, its words (data, written as text) and a quiet second line.</summary>
public sealed record ChatOption(string Value, string Words, string? Sub = null);

/// <summary>A group of the composer's menu: pick one of the options (the model, the effort). The first group's chosen words name the key on a wide window.</summary>
public sealed record ChatChoice(string Name, string LabelKey, IReadOnlyList<ChatOption> Options, string? Value = null);

/// <summary>A switch of the composer's menu (tools, memory): posted as <c>Name=on</c> while it is on.</summary>
public sealed record ChatSwitch(string Name, string LabelKey, bool On = false);

/// <summary>
/// The one menu key at the left of the field: the app's choices as real radios and checkboxes inside the browser's own <c>details</c>, so they go with the form also without script. A long group (more than eight) has a search
/// that narrows it (script). The choices stand in the order given: put the recently used first.
/// </summary>
public sealed class ChatChoices(IReadOnlyList<ChatChoice> choices, IReadOnlyList<ChatSwitch>? switches = null) : IComponent
{
    private const int Searched = 8;

    public void Write(ref Html h)
    {
        h.Use("c/Chat.css"); h.Use("c/Menu.js");
        var named = choices.Count > 0 ? choices[0].Options.FirstOrDefault(o => o.Value == choices[0].Value) ?? choices[0].Options.FirstOrDefault() : null;
        h.Open(Tag.BMenu); h.Class("chat-choices"u8);
        Menu.Begin(ref h, alignStart: true);
        h.Open(Tag.Summary); h.Class("btn"u8); h.Class("quiet"u8); h.Class("chat-key"u8); h.AttrT(Attr.AriaLabel, "chatpart.choices"); h.AttrT(Attr.Title, "chatpart.choices");
        Icon.Write(ref h, Ic.Sliders);
        h.Open(Tag.Span); h.Class("chat-named"u8); h.Text(named?.Words ?? ""); h.Close(Tag.Span);
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("menu"u8); h.Class("chat-panel"u8);
        for (var g = 0; g < choices.Count; g++)
        {
            var choice = choices[g];
            var chosen = choice.Options.Any(o => o.Value == choice.Value) ? choice.Value : choice.Options.FirstOrDefault()?.Value;
            h.Open(Tag.Div); h.Class("chat-group"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, choice.LabelKey);
            h.Open(Tag.Div); h.Class("menu-label"u8); h.T(choice.LabelKey); h.Close(Tag.Div);
            if (choice.Options.Count > Searched)
            {
                h.Open(Tag.Input); h.Set(Attr.Type, "search"); h.Class("chat-find"u8); h.AttrT(Attr.Placeholder, "common.search"); h.AttrT(Attr.AriaLabel, "common.search"); h.Set(Attr.Autocomplete, "off");
            }
            foreach (var o in choice.Options)
            {
                h.Open(Tag.Label); h.Class("chat-option"u8);
                h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, choice.Name); h.Set(Attr.Value, o.Value); if (o.Value == chosen) h.Flag(Attr.Checked);
                h.Open(Tag.Span); h.Open(Tag.Span); h.Class("chat-option-words"u8); h.Text(o.Words); h.Close(Tag.Span);
                if (o.Sub is not null) { h.Open(Tag.Small); h.Text(o.Sub); h.Close(Tag.Small); }
                h.Close(Tag.Span);
                h.Close(Tag.Label);
            }
            h.Close(Tag.Div);
        }
        if (switches is { Count: > 0 })
        {
            h.Open(Tag.Div); h.Class("chat-group"u8);
            foreach (var s in switches)
            {
                h.Open(Tag.Label); h.Class("chat-option"u8);
                h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, s.Name); if (s.On) h.Flag(Attr.Checked);
                h.Open(Tag.Span); h.T(s.LabelKey); h.Close(Tag.Span);
                h.Close(Tag.Label);
            }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Details);
        h.Close(Tag.BMenu);
    }
}
