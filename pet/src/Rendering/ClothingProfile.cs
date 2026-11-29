namespace Blockmate.Shared
{
    // Both the desktop pet and the skin studio deform the same classic torso lattice.
    internal static class ClothingProfile
    {
        internal const string Female = "soft125";
        // Historical female IDs are accepted on read; newly saved works use Female.
        internal static bool IsFemale(string profile)
        {
            return profile==Female || profile=="soft15" || profile=="full2";
        }
        static readonly double[] rows = { 0, .05, .26, .55, .83, 1, .92, .55, .19, .035, 0, 0, 0 };
        static readonly double[] columns = { .36, .75, 1, .97, .91, .97, 1, .75, .36 };

        // Model pixels: column 0..8 from viewer's left, row 0..12 from neck,
        // z from the original back (-2) to the original front (+2).
        internal static double Depth(int column, int row, double z)
        {
            double portion = (z + 2) * .25;
            return 1.25 * rows[row] * columns[column] * portion * portion;
        }
    }
}
