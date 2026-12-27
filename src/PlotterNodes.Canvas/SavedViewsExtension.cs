using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Media3D;
using Dynamo.Wpf.Extensions;
using Dynamo.Wpf.ViewModels.Watch3D;
using HxPerspectiveCamera = HelixToolkit.Wpf.SharpDX.PerspectiveCamera;

namespace Plotter.Canvas
{
    /// <summary>
    /// Dynamo view extension that lets the user save and restore 3D background preview camera
    /// states from a "Saved Views" list in the menu bar (Extensions -> Saved Views).
    /// </summary>
    public sealed class SavedViewsExtension : IViewExtension
    {
        private sealed class SavedView
        {
            public string Name { get; set; }
            public double EyeX { get; set; }
            public double EyeY { get; set; }
            public double EyeZ { get; set; }
            public double LookX { get; set; }
            public double LookY { get; set; }
            public double LookZ { get; set; }
            public double UpX { get; set; }
            public double UpY { get; set; }
            public double UpZ { get; set; }
            public double FieldOfView { get; set; }
        }

        private static readonly string StorePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "PlotterNodes", "saved_views.json");

        private ViewLoadedParams loaded;
        private MenuItem rootMenu;
        private readonly List<SavedView> views = new List<SavedView>();

        public string UniqueId => "9B1C2E4F-7D3A-4E8B-9C12-4F5E6A7B8C01";
        public string Name => "Saved Views";

        public void Startup(ViewStartupParams viewStartupParams) { }

        public void Loaded(ViewLoadedParams viewLoadedParams)
        {
            loaded = viewLoadedParams;
            LoadViews();
            rootMenu = new MenuItem { Header = "Saved Views" };
            RebuildMenu();
            loaded.AddExtensionMenuItem(rootMenu);
        }

        public void Shutdown()
        {
            loaded = null;
            rootMenu = null;
        }

        public void Dispose() => Shutdown();

        private void RebuildMenu()
        {
            if (rootMenu == null) return;
            rootMenu.Items.Clear();

            var saveItem = new MenuItem { Header = "Save Current View..." };
            saveItem.Click += (s, e) => SaveCurrentView();
            rootMenu.Items.Add(saveItem);

            if (views.Count == 0) return;

            rootMenu.Items.Add(new Separator());
            foreach (var v in views)
            {
                var view = v;
                var item = new MenuItem { Header = view.Name };
                item.Click += (s, e) => RestoreView(view);
                rootMenu.Items.Add(item);
            }

            rootMenu.Items.Add(new Separator());
            var deleteMenu = new MenuItem { Header = "Delete View" };
            for (var i = 0; i < views.Count; i++)
            {
                var index = i;
                var delItem = new MenuItem { Header = views[i].Name };
                delItem.Click += (s, e) =>
                {
                    views.RemoveAt(index);
                    SaveViews();
                    RebuildMenu();
                };
                deleteMenu.Items.Add(delItem);
            }
            rootMenu.Items.Add(deleteMenu);

            var clearItem = new MenuItem { Header = "Clear All Views" };
            clearItem.Click += (s, e) =>
            {
                views.Clear();
                SaveViews();
                RebuildMenu();
            };
            rootMenu.Items.Add(clearItem);
        }

        private void SaveCurrentView()
        {
            var bg = loaded?.BackgroundPreviewViewModel as HelixWatch3DViewModel;
            var cam = bg?.Camera;
            if (cam == null)
            {
                MessageBox.Show(loaded?.DynamoWindow, "No 3D background preview camera is available.", "Saved Views",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var name = PromptName($"View {views.Count + 1}");
            if (string.IsNullOrWhiteSpace(name)) return;
            name = name.Trim();

            var fov = cam is HxPerspectiveCamera pc ? pc.FieldOfView : 45.0;
            var entry = new SavedView
            {
                Name = name,
                EyeX = cam.Position.X, EyeY = cam.Position.Y, EyeZ = cam.Position.Z,
                LookX = cam.LookDirection.X, LookY = cam.LookDirection.Y, LookZ = cam.LookDirection.Z,
                UpX = cam.UpDirection.X, UpY = cam.UpDirection.Y, UpZ = cam.UpDirection.Z,
                FieldOfView = fov,
            };

            var existing = views.FindIndex(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing >= 0) views[existing] = entry;
            else views.Add(entry);

            SaveViews();
            RebuildMenu();
        }

        private void RestoreView(SavedView view)
        {
            var bg = loaded?.BackgroundPreviewViewModel as HelixWatch3DViewModel;
            if (bg == null) return;

            bg.SetCameraData(new CameraData
            {
                Name = view.Name,
                EyeX = view.EyeX, EyeY = view.EyeY, EyeZ = view.EyeZ,
                LookX = view.LookX, LookY = view.LookY, LookZ = view.LookZ,
                UpX = view.UpX, UpY = view.UpY, UpZ = view.UpZ,
            });
            if (bg.Camera is HxPerspectiveCamera pc && view.FieldOfView > 0)
            {
                pc.FieldOfView = view.FieldOfView;
            }
            // Fallback direct assignment in case SetCameraData ignores any field.
            if (bg.Camera != null)
            {
                bg.Camera.Position = new Point3D(view.EyeX, view.EyeY, view.EyeZ);
                bg.Camera.LookDirection = new Vector3D(view.LookX, view.LookY, view.LookZ);
                bg.Camera.UpDirection = new Vector3D(view.UpX, view.UpY, view.UpZ);
            }
        }

        private string PromptName(string defaultName)
        {
            var win = new Window
            {
                Title = "Save 3D View",
                Width = 300,
                Height = 135,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize,
                Owner = loaded?.DynamoWindow,
            };
            var box = new TextBox { Text = defaultName, Margin = new Thickness(0, 6, 0, 10) };
            box.SelectAll();
            var ok = new Button { Content = "Save", Width = 72, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Width = 72, IsCancel = true };
            ok.Click += (s, e) => { win.DialogResult = true; win.Close(); };

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var panel = new StackPanel { Margin = new Thickness(12) };
            panel.Children.Add(new TextBlock { Text = "View name:" });
            panel.Children.Add(box);
            panel.Children.Add(buttons);
            win.Content = panel;
            win.Loaded += (s, e) => box.Focus();

            return win.ShowDialog() == true ? box.Text : null;
        }

        private void LoadViews()
        {
            views.Clear();
            try
            {
                if (!File.Exists(StorePath)) return;
                var loadedList = JsonSerializer.Deserialize<List<SavedView>>(File.ReadAllText(StorePath));
                if (loadedList != null) views.AddRange(loadedList);
            }
            catch
            {
                // Ignore corrupt settings file; start with an empty list.
            }
        }

        private void SaveViews()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(StorePath));
                File.WriteAllText(StorePath, JsonSerializer.Serialize(views, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch
            {
                // Ignore write failures (e.g. read-only profile).
            }
        }
    }
}
