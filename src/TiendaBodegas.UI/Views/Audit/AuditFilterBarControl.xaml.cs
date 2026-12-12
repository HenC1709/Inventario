using System.Windows;
using System.Windows.Controls;

namespace TiendaBodegas.UI.Views.Audit;

public partial class AuditFilterBarControl : UserControl
{
    public AuditFilterBarControl()
    {
        InitializeComponent();
    }

    private void CustomRangeButton_Click(object sender, RoutedEventArgs e)
    {
        FromDateSelector.Focus();
    }
}
