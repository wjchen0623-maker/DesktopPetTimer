using System.Windows;

// The two drawings share points along the face, timer and lower body. Move each
// drawing toward the same intermediate geometry before mixing its pixels.
internal sealed class PetPoseAlignment
{
    private readonly Rect restScreen, actionScreen;
    private readonly double[] restRows, actionRows;

    internal PetPoseAlignment(Rect restScreen, Rect actionScreen, double restFace, double actionFace,
        int restHem, int actionHem, int restKnee, int actionKnee)
    {
        this.restScreen = restScreen;
        this.actionScreen = actionScreen;
        restRows = Rows(restScreen, restFace, restHem, restKnee);
        actionRows = Rows(actionScreen, actionFace, actionHem, actionKnee);
    }

    private static double[] Rows(Rect screen, double face, int hem, int knee)
    {
        return new[] { 0, face, screen.Top, screen.Bottom, hem / 1536.0, knee / 1536.0, 1400 / 1536.0, 1 };
    }

    internal Point Map(Point point, bool isRest, double weight)
    {
        double[] source = isRest ? restRows : actionRows;
        double[] target = isRest ? actionRows : restRows;
        int row = 0;
        while (row < source.Length - 2 && point.Y > source[row + 1]) row++;
        double position = (point.Y - source[row]) / (source[row + 1] - source[row]);
        double y = PetPoseMotion.Lerp(target[row], target[row + 1], position);

        Rect from = isRest ? restScreen : actionScreen;
        Rect to = isRest ? actionScreen : restScreen;
        double x = to.X + (point.X - from.X) * to.Width / from.Width;
        double heightWeight = PetPoseMotion.Smooth((point.Y - source[1]) / (from.Top - source[1])) *
            PetPoseMotion.Smooth((source[4] - point.Y) / (source[4] - from.Bottom));
        double widthWeight = PetPoseMotion.Smooth(point.X / from.Left) *
            PetPoseMotion.Smooth((1 - point.X) / (1 - from.Right));
        return new Point(PetPoseMotion.Lerp(point.X, x, weight * heightWeight * widthWeight),
            PetPoseMotion.Lerp(point.Y, y, weight));
    }
}
