using System.Windows.Media.Imaging;

namespace Yoshino_USC
{
    /// <summary>One labelled frame used by the sequence/CG-diff players.</summary>
    internal sealed class SequenceFrame
    {
        public string Label { get; init; } = string.Empty;
        public BitmapSource Image { get; init; } = null!;
    }
}
