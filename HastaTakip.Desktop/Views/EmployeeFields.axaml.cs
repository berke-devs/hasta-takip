using Avalonia.Controls;

namespace HastaTakip.Desktop.Views;

public partial class EmployeeFields : UserControl
{
    public EmployeeFields() => InitializeComponent();

    public void FocusFirst() => FirstNameBox.Focus();
}
