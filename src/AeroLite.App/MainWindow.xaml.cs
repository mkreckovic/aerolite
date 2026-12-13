using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace AeroLite.App;

public partial class MainWindow : FluentWindow
{
    public MainWindow()
    {
        InitializeComponent();
        SystemThemeWatcher.Watch(this);
        IsVisibleChanged += (_, e) => (DataContext as MainViewModel)?.SetWindowVisible((bool)e.NewValue);
    }


    public bool ExitRequested { get; set; }

    private ThemeEditorWindow? _themeEditor;

    private async void EditTheme_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel main)
            return;

        if (_themeEditor is null)
        {
            _themeEditor = new ThemeEditorWindow { DataContext = new ThemeEditorViewModel(main.Keyboard), Owner = this };
            _themeEditor.Closed += (_, _) => _themeEditor = null;
            _themeEditor.Show();
        }

        _themeEditor.Activate();
        if (_themeEditor.DataContext is ThemeEditorViewModel editor)
            await editor.OpenAsync(main.Keyboard.SelectedTile);
    }

    private void ThemeList_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // The list has no size yet at this point, so scrolling waits until it has been laid out.
        if (sender is ListBox { IsVisible: true } list)
            Dispatcher.BeginInvoke(() => list.ScrollIntoView(list.SelectedItem), DispatcherPriority.Loaded);
    }

    /// <summary>Closes the theme editor, asking about unsaved changes first. Returns false when the user cancels.</summary>
    public async Task<bool> CloseEditorAsync()
    {
        if (_themeEditor is not { } editor)
            return true;

        if (editor.HasUnsavedChanges)
        {
            // The editor is hidden together with this window while the app sits in the tray.
            Show();
            editor.Activate();
        }

        return await editor.TryCloseAsync();
    }

    // Closing the window keeps the app in the tray; Exit in the tray menu shuts it down.
    protected override void OnClosing(CancelEventArgs e)
    {
        if (ExitRequested)
            return;

        e.Cancel = true;
        Hide();
        Dispatcher.BeginInvoke(MemoryTrim.Run, DispatcherPriority.ApplicationIdle);
    }

    // Hotkeys can change the keyboard and screen brightness while the window is open but not in front.
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (DataContext is not MainViewModel main)
            return;

        _ = main.Keyboard.ConnectAsync();
        _ = main.Display.RefreshAsync();
    }
}
