namespace DesktopPetTimer.Mobile;

internal readonly record struct BubbleBounds(int X, int Y, int Width, int Height);

internal static class BubblePlacement
{
    internal static BubbleBounds Place(BubbleBounds pet, int screenWidth, int screenHeight, int wantedWidth, int wantedHeight, int margin, bool editing)
    {
        int width = Math.Min(wantedWidth, Math.Max(1, screenWidth - margin * 2));
        int height = Math.Min(wantedHeight, Math.Max(1, screenHeight - margin * 2));
        if (editing) height = Math.Min(height, Math.Max(1, (int)((screenHeight - margin * 2) * .55)));
        int maxX = Math.Max(margin, screenWidth - margin - width);
        int maxY = Math.Max(margin, screenHeight - margin - height);
        int x = Math.Clamp(pet.X + (pet.Width - width) / 2, margin, maxX);
        if (editing) return new(x, margin, width, height);

        int left = pet.X - margin - width, right = pet.X + pet.Width + margin;
        int above = pet.Y - margin - height, below = pet.Y + pet.Height + margin;
        int alignedY = Math.Clamp(pet.Y, margin, maxY);
        if (right <= maxX) return new(right, alignedY, width, height);
        if (left >= margin) return new(left, alignedY, width, height);
        if (above >= margin) return new(x, above, width, height);
        if (below <= maxY) return new(x, below, width, height);

        int y = pet.Y >= screenHeight - pet.Y - pet.Height ? above : below;
        return new(x, Math.Clamp(y, margin, maxY), width, height);
    }
}
