using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace AeroLite.App;

public partial class ThemeEditorWindow : FluentWindow
{
    private bool _pressClosedColourEditor;
    private bool _closeConfirmed;

    public ThemeEditorWindow()
    {
        InitializeComponent();
        SystemThemeWatcher.Watch(this);

        DataContextChanged += (_, _) =>
        {
            if (ViewModel is { } viewModel)
            {
                viewModel.ConfirmDelete = ConfirmDeleteAsync;
                viewModel.ConfirmUnsaved = ConfirmUnsavedAsync;
            }
        };
    }

    public bool HasUnsavedChanges => ViewModel is { HasChanges: true };

    private ThemeEditorViewModel? ViewModel => DataContext as ThemeEditorViewModel;

    /// <summary>Asks about unsaved changes, then closes. Returns false when the user cancels.</summary>
    public async Task<bool> TryCloseAsync()
    {
        if (ViewModel is { } viewModel && !await viewModel.ResolveChangesAsync())
            return false;

        _closeConfirmed = true;
        Close();
        return true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        ColourPopup.IsOpen = false;
        base.OnClosing(e);
        if (_closeConfirmed || !HasUnsavedChanges || Owner is MainWindow { ExitRequested: true })
        {
            // Right after the question about unsaved changes, Windows would bring another program to the front.
            Owner?.Activate();
            return;
        }

        // This close is cancelled and repeated once the question is answered. The question is posted,
        // because Close throws when it is called while this close is still being handled.
        e.Cancel = true;
        Dispatcher.BeginInvoke(() => _ = TryCloseAsync());
    }

    protected override void OnClosed(EventArgs e)
    {
        ViewModel?.Dispose();
        base.OnClosed(e);
    }

    // The colour pop-up is closed here and not by WPF, so that a press on the swatch or the button that
    // opens it can be told apart: that press closes it, and the click that follows must not open it again.
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        bool closes = ColourPopup.IsOpen && !IsInColourEditor(e.OriginalSource);
        _pressClosedColourEditor = closes;
        if (closes)
            ColourPopup.IsOpen = false;

        base.OnPreviewMouseDown(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        // A click made with the keyboard has no mouse press of its own.
        _pressClosedColourEditor = false;
        if (e.Key == Key.Escape && ColourPopup.IsOpen)
        {
            ColourPopup.IsOpen = false;
            e.Handled = true;
        }

        base.OnPreviewKeyDown(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        ColourPopup.IsOpen = false;
        base.OnDeactivated(e);
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        ColourPopup.IsOpen = false;
        base.OnLocationChanged(e);
    }

    // Events from inside the pop-up also pass through the window, because the pop-up is its logical child.
    private bool IsInColourEditor(object source)
    {
        DependencyObject? current = source as DependencyObject;
        while (current is not null)
        {
            if (current == ColourPopup.Child)
                return true;

            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private async Task<bool> ConfirmDeleteAsync(KeyboardTheme theme)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = "Delete theme",
            Content = $"Delete the theme \"{theme.Name}\"? This cannot be undone.",
            PrimaryButtonText = "Delete",
            CloseButtonText = "Cancel",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        return await box.ShowDialogAsync() == Wpf.Ui.Controls.MessageBoxResult.Primary;
    }

    private async Task<UnsavedChoice> ConfirmUnsavedAsync(KeyboardTheme theme)
    {
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = "Unsaved changes",
            Content = $"Save the changes to \"{theme.Name}\"?",
            PrimaryButtonText = "Save",
            SecondaryButtonText = "Discard",
            CloseButtonText = "Cancel",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        return await box.ShowDialogAsync() switch
        {
            Wpf.Ui.Controls.MessageBoxResult.Primary => UnsavedChoice.Save,
            Wpf.Ui.Controls.MessageBoxResult.Secondary => UnsavedChoice.Discard,
            _ => UnsavedChoice.Cancel,
        };
    }

    private void ThemeName_LostFocus(object sender, RoutedEventArgs e) => ViewModel?.FinishRename();

    private void Hex_LostFocus(object sender, RoutedEventArgs e) => ViewModel?.FinishHex();

    private void Swatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: SwatchViewModel swatch } || ViewModel is not { } viewModel)
            return;

        if (viewModel.SelectedSwatch != swatch)
            viewModel.SelectSwatch(swatch);
        else if (!_pressClosedColourEditor)
            OpenColourEditor();
    }

    private void EditColour_Click(object sender, RoutedEventArgs e)
    {
        if (!_pressClosedColourEditor)
            OpenColourEditor();
    }

    private void AddColour_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } viewModel)
            return;

        SwatchViewModel? before = viewModel.SelectedSwatch;
        viewModel.AddSwatchCommand.Execute(null);

        // The new swatch has no element to anchor the editor to until the list has been laid out.
        if (viewModel.SelectedSwatch != before)
            Dispatcher.BeginInvoke(OpenColourEditor, DispatcherPriority.Loaded);
    }

    private void RemoveColour_Click(object sender, RoutedEventArgs e)
    {
        ColourPopup.IsOpen = false;
        ViewModel?.RemoveSwatchCommand.Execute(null);
    }

    private void OpenColourEditor()
    {
        if (ViewModel?.SelectedSwatch is not { } swatch)
            return;

        ColourPopup.PlacementTarget = PaletteItems.ItemContainerGenerator.ContainerFromItem(swatch) as UIElement ?? PaletteItems;
        ColourPopup.IsOpen = true;
    }

    private void Picture_KeyPressed(KeyViewModel key)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            ViewModel?.PickFrom(key);
        else
            ViewModel?.Paint(key);
    }

    private void Picture_KeyDraggedOver(KeyViewModel key)
    {
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            ViewModel?.Paint(key, continues: true);
    }
}
