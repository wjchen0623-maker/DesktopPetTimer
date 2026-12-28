using System.Linq;
using System.Windows;
using System.Windows.Media;

// Plain vector paths from one character pack, compiled once when that pack loads.
internal sealed class PetThoughtArt
{
    public string[] outlines { get; set; }
    public string crest { get; set; }
    public string inlay { get; set; }
    public string badge { get; set; }
    public string lines { get; set; }
    internal Geometry[] Outlines { get; private set; }
    internal Geometry Crest, Inlay, Badge, Lines;

    internal static PetThoughtArt Load(PetCharacterPack pack)
    {
        PetThoughtArt art;
        if (pack.thoughtBubble == null)
            art = new PetThoughtArt { crest = "M143,36 L143,20 Q143,9 155,9 L161,9 Q173,9 173,20 L173,36 Z" };
        else
        {
            string file = pack.Assets.IsEmbedded ? "Characters." + pack.id + "." + pack.thoughtBubble : pack.thoughtBubble;
            art = pack.Assets.Json<PetThoughtArt>(file);
        }
        // The body canvas is inset 16 DIP below the crest. Each has its own coordinates.
        var body = new Rect(0, 0, ThoughtBubbleView.NaturalWidth, 115);
        var top = new Rect(0, 0, ThoughtBubbleView.NaturalWidth, 146);
        if (art.outlines != null)
        {
            PetPackAssets.Require(art.outlines.Length == ThoughtBubbleView.ShapeCount, "思考框需要三款轮廓。");
            art.Outlines = art.outlines.Select(path => Parse(path, body)).ToArray();
        }
        art.Crest = Parse(art.crest, top);
        if (art.inlay != null) art.Inlay = Parse(art.inlay, top);
        if (art.badge != null) art.Badge = Parse(art.badge, top);
        if (art.lines != null) art.Lines = Parse(art.lines, body);
        return art;
    }

    private static Geometry Parse(string path, Rect area)
    {
        PetPackAssets.Require(!string.IsNullOrWhiteSpace(path) && path.Length <= 4096, "思考框路径为空或过长。");
        Geometry geometry = Geometry.Parse(path);
        PetPackAssets.Require(!geometry.Bounds.IsEmpty && area.Contains(geometry.Bounds), "思考框图案超出画布。");
        geometry.Freeze();
        return geometry;
    }
}
