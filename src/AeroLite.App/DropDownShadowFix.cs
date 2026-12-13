using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace AeroLite.App;

/// <summary>
/// Workaround for the WPF-UI drop-down list. Its template slides the list into place and, on a separate
/// timer, takes the list's shadow away and puts it back. When the two did not line up the list stayed
/// drawn too high, with its first row cut off, until the pointer moved over it. Keeping the shadow on
/// removes the second timer; the slide itself is left as the library made it.
/// </summary>
internal static class DropDownShadowFix
{
    private const string ListBorderName = "DropDownBorder";

    public static void Register() =>
        EventManager.RegisterClassHandler(
            typeof(ComboBox), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnComboBoxLoaded));

    private static void OnComboBoxLoaded(object sender, RoutedEventArgs e)
    {
        var comboBox = (ComboBox)sender;
        comboBox.ApplyTemplate();
        if (comboBox.Template?.FindName(ListBorderName, comboBox) is Border list
            && VisualTreeHelper.GetParent(list) is EffectThicknessDecorator decorator)
        {
            decorator.AnimationDelay = TimeSpan.Zero;
        }
    }
}
