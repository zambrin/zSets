using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using ZSets.App.ViewModels;

namespace ZSets.App.Taskbar;

/// <summary>
/// The notification-area icon (H.NotifyIcon.WinUI): a click opens zSets, the right-click menu is
/// <see cref="TaskbarViewModel.TrayItems"/> drawn as a native menu (follows the Windows theme, needs no window).
/// </summary>
internal sealed partial class TrayIcon : IDisposable
{
    private readonly TaskbarViewModel _taskbar;
    private readonly TaskbarIcon _icon;
    private readonly System.Drawing.Icon _image;
    private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();

    public TrayIcon(TaskbarViewModel taskbar, string iconPath)
    {
        _taskbar = taskbar;
        _image = new System.Drawing.Icon(iconPath);
        _icon = new TaskbarIcon
        {
            Icon = _image,
            ToolTipText = taskbar.ToolTip,
            ContextMenuMode = ContextMenuMode.PopupMenu,
            MenuActivation = PopupActivationMode.RightClick,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(() => Run(AppCommand.Show)),
            ContextFlyout = Menu(taskbar.TrayItems),
        };
        try
        {
            // No efficiency mode: the app should not lower its own priority behind the user's back.
            _icon.ForceCreate(enablesEfficiencyMode: false);
        }
        catch
        {
            _icon.Dispose();
            _image.Dispose();
            throw;
        }

        taskbar.PropertyChanged += OnChanged;
    }

    public void Dispose()
    {
        _taskbar.PropertyChanged -= OnChanged;
        _icon.Dispose();
        _image.Dispose();
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TaskbarViewModel.ToolTip))
        {
            _icon.ToolTipText = _taskbar.ToolTip;
        }
        else if (e.PropertyName == nameof(TaskbarViewModel.TrayItems))
        {
            _icon.ContextFlyout = Menu(_taskbar.TrayItems);
        }
    }

    private MenuFlyout Menu(IReadOnlyList<TrayItem> items)
    {
        var menu = new MenuFlyout();
        foreach (var item in items)
        {
            if (item.IsSeparator)
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                continue;
            }

            var command = item.Command;
            menu.Items.Add(new MenuFlyoutItem
            {
                Text = item.Text,
                IsEnabled = command is not null,
                Command = command is null ? null : new RelayCommand(() => Run(command)),
            });
        }

        return menu;
    }

    /// <summary>Menu clicks may arrive on the tray's own thread: commands run on the UI thread.</summary>
    private void Run(AppCommand command) => _ui.TryEnqueue(() => _ = _taskbar.RunAsync(command));
}
