using Playnite.SDK;
using Playnite.SDK.Plugins;
using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace HomeShelves
{
    // Finds the sidebar button whose wrapper holds the given SidebarItem and runs its command.
    // Playnite wraps each item in a view model with "SideItem" and "Command" properties (Playnite 10).
    internal static class SidebarOpener
    {
        private static readonly ILogger _logger = LogManager.GetLogger();

        public static bool Open(DependencyObject root, SidebarItem item)
        {
            if (root == null)
                return false;
            try
            {
                var command = Find(root, item);
                if (command == null || !command.CanExecute(null))
                    return false;
                command.Execute(null);
                return true;
            }
            catch (Exception e)
            {
                _logger.Error(e, "Home Shelves: opening the Home page failed");
                return false;
            }
        }

        private static ICommand Find(DependencyObject node, SidebarItem item)
        {
            if (node is FrameworkElement element && element.DataContext != null)
            {
                var type = element.DataContext.GetType();
                var sideItem = type.GetProperty("SideItem")?.GetValue(element.DataContext);
                if (ReferenceEquals(sideItem, item) && type.GetProperty("Command")?.GetValue(element.DataContext) is ICommand command)
                    return command;
            }

            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
            {
                var found = Find(VisualTreeHelper.GetChild(node, i), item);
                if (found != null)
                    return found;
            }
            return null;
        }
    }
}
