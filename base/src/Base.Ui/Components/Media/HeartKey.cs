namespace Base.Ui;

/// <summary>The heart of a title or a song as a key of its own, for any row or bar an app writes: the same small post form a <see cref="MediaCard"/> and a <see cref="Track"/> have, so a page's one script answers all of them in place. <paramref name="title"/> names the thing in the key's label.</summary>
public sealed class HeartKey(MediaHeart heart, string title) : IComponent
{
    public void Write(ref Html h) => MediaCard.WriteHeartForm(ref h, heart, title);
}
