using System.ComponentModel;
using System.Windows;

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

    private async void EditThemes_Click(object sender, RoutedEventArgs e)
    {
        if (_themeEditor is not null)
        {
            _themeEditor.Activate();
            return;
        }

        if (DataContext is not MainViewModel main)
            return;

        var viewModel = new ThemeEditorViewModel(main.Keyboard);
        _themeEditor = new ThemeEditorWindow { DataContext = viewModel, Owner = this };
        _themeEditor.Closed += (_, _) => _themeEditor = null;
        _themeEditor.Show();
        await viewModel.InitializeAsync();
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
