using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Dynamo.Graph.Nodes;
using Dynamo.Graph.Workspaces;
using Dynamo.Models;
using Dynamo.ViewModels;
using Dynamo.Wpf.Extensions;
using Dynamo.Wpf.ViewModels.Watch3D;

namespace Plotter.Canvas
{
    /// <summary>
    /// Dynamo view extension that snapshots the current 3D background preview camera as two
    /// Dynamo points (eye and target) and places them onto the active canvas as Code Blocks.
    /// </summary>
    public sealed class CameraSnapshotExtension : IViewExtension
    {
        private ViewLoadedParams loaded;
        private MenuItem menuItem;

        public string UniqueId => "9B1C2E4F-7D3A-4E8B-9C12-4F5E6A7B8C02";
        public string Name => "Camera Snapshot";

        public void Startup(ViewStartupParams viewStartupParams) { }

        public void Loaded(ViewLoadedParams viewLoadedParams)
        {
            loaded = viewLoadedParams;
            menuItem = new MenuItem
            {
                Header = "Snapshot View to Canvas (Eye & Target)",
                ToolTip = "Capture the current 3D view's eye and target points and place them on the canvas",
            };
            menuItem.Click += (s, e) => PasteSnapshot();
            loaded.AddExtensionMenuItem(menuItem);
        }

        public void Shutdown()
        {
            loaded = null;
            menuItem = null;
        }

        public void Dispose() => Shutdown();

        private void PasteSnapshot()
        {
            if (!TryGetCameraPoints(out var ex, out var ey, out var ez, out var tx, out var ty, out var tz))
            {
                MessageBox.Show(loaded?.DynamoWindow, "No 3D background preview camera is available.", Name,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var dvm = loaded?.DynamoWindow?.DataContext as DynamoViewModel;
            var ws = loaded?.CurrentWorkspaceModel as WorkspaceModel;
            var lib = dvm?.Model?.EngineController?.LibraryServices;
            if (ws == null || lib == null)
            {
                MessageBox.Show(loaded?.DynamoWindow, "No active workspace is available.", Name,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var eyeCode = FormatPointCode("eye", ex, ey, ez);
            var targetCode = FormatPointCode("target", tx, ty, tz);

            var eyeNode = new CodeBlockNodeModel(eyeCode, 0, 0, lib, ws.ElementResolver) { Name = "Eye" };
            loaded.CommandExecutive.ExecuteCommand(
                new DynamoModel.CreateNodeCommand(eyeNode, 0, 0, defaultPosition: true, transformCoordinates: false),
                UniqueId, Name);

            var targetNode = new CodeBlockNodeModel(targetCode, eyeNode.X, eyeNode.Y + 120, lib, ws.ElementResolver) { Name = "Target" };
            loaded.CommandExecutive.ExecuteCommand(
                new DynamoModel.CreateNodeCommand(targetNode, eyeNode.X, eyeNode.Y + 120, defaultPosition: false, transformCoordinates: false),
                UniqueId, Name);
        }

        private bool TryGetCameraPoints(out double ex, out double ey, out double ez, out double tx, out double ty, out double tz)
        {
            ex = ey = ez = tx = ty = tz = 0;
            var bg = loaded?.BackgroundPreviewViewModel;
            if (bg == null) return false;

            double hx, hy, hz, lx, ly, lz;
            if (bg is HelixWatch3DViewModel helix && helix.Camera != null)
            {
                hx = helix.Camera.Position.X;
                hy = helix.Camera.Position.Y;
                hz = helix.Camera.Position.Z;
                lx = helix.Camera.LookDirection.X;
                ly = helix.Camera.LookDirection.Y;
                lz = helix.Camera.LookDirection.Z;
            }
            else
            {
                var info = bg.GetCameraInformation();
                if (info == null) return false;
                hx = info.EyeX;
                hy = info.EyeY;
                hz = info.EyeZ;
                lx = info.LookX;
                ly = info.LookY;
                lz = info.LookZ;
            }

            // Helix background preview is Y-up (x, z, -y); convert to Dynamo Z-up (x, -z, y).
            ex = hx;
            ey = -hz;
            ez = hy;
            tx = hx + lx;
            ty = -(hz + lz);
            tz = hy + ly;
            return true;
        }

        private static string FormatPointCode(string label, double x, double y, double z)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "// {0}\nPoint.ByCoordinates({1:0.####}, {2:0.####}, {3:0.####});",
                label, x, y, z);
        }
    }
}
