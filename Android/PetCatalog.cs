using Android.Content;
using Android.Graphics;
using System.Text.Json;

namespace DesktopPetTimer.Mobile;

internal sealed record PetPose(string CharacterId, string Character, string Id, string Style,
    string Label, string Image, float[] Screen, string Accent)
{
    public string Key => CharacterId + "/" + Id;
    public override string ToString() => $"{Character} · {Style} · {Label}";
}

internal static class PetCatalog
{
    private static IReadOnlyList<PetPose>? poses;

    internal static IReadOnlyList<PetPose> All(Context context)
    {
        if (poses is not null) return poses;
        using var stream = context.Assets!.Open("pets/catalog.json");
        using var document = JsonDocument.Parse(stream);
        poses = document.RootElement.EnumerateArray().Select(item => new PetPose(
            item.GetProperty("characterId").GetString()!, item.GetProperty("character").GetString()!,
            item.GetProperty("id").GetString()!, item.GetProperty("style").GetString()!,
            item.GetProperty("label").GetString()!, item.GetProperty("image").GetString()!,
            item.GetProperty("screen").EnumerateArray().Select(n => n.GetSingle()).ToArray(),
            item.GetProperty("accent").GetString() ?? "#DA5274")).ToList();
        return poses;
    }

    internal static PetPose Current(Context context)
    {
        string key = Preferences.Get(context).GetString("pose", "sparxie/portrait-original")!;
        return All(context).FirstOrDefault(item => item.Key == key)
            ?? All(context).First(item => item.CharacterId == "sparxie");
    }

    internal static Bitmap Load(Context context, PetPose pose)
    {
        using var input = context.Assets!.Open(pose.Image);
        return BitmapFactory.DecodeStream(input) ?? throw new InvalidDataException(pose.Image);
    }
}

internal static class Preferences
{
    internal static ISharedPreferences Get(Context context) =>
        context.GetSharedPreferences("pet", FileCreationMode.Private)!;

    internal static int Dp(Context context, float n) => (int)Math.Round(n * context.Resources!.DisplayMetrics!.Density);
}
