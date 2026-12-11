namespace LibreHardwareMonitor.Windows.Forms.UI;

public class FavoritesNode : Node, IExpandPersistNode
{
    public FavoritesNode(string text)
        : base(text)
    {
    }

    public bool Expanded { get; set; } = true;
}