namespace Blockmate.Shared
{
    // Both the desktop pet and the skin studio deform the same classic torso lattice.
    internal static class ClothingProfile
    {
        internal const string Soft = "soft15";
        internal const string Full = "full2";
        static readonly double[] rows = { 0, .05, .26, .55, .83, 1, .92, .55, .19, .035, 0, 0, 0 };
        static readonly double[] columns = { .36, .75, 1, .97, .91, .97, 1, .75, .36 };

        // Model pixels: column 0..8 from viewer's left, row 0..12 from neck,
        // z from the original back (-2) to the original front (+2).
        internal static double Depth(int column, int row, double z)
        {
            return Depth(Full,column,row,z);
        }
        internal static double Depth(string profile,int column,int row,double z)
        {
            double portion = (z + 2) * .25;
            return (profile==Soft?1.5:profile==Full?2.0:0.0) * rows[row] * columns[column] * portion * portion;
        }
    }
}
