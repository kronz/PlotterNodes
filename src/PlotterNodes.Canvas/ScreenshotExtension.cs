using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dynamo.Graph.Workspaces;
using Dynamo.Models;
using Dynamo.ViewModels;
using Dynamo.Wpf.Extensions;
using HelixToolkit.Wpf.SharpDX;

namespace Plotter.Canvas
{
    /// <summary>
    /// Dynamo view extension that, when active, exports a JPG screenshot of the current 3D
    /// background preview to the live .dyn file's directory with a timestamped filename after
    /// each graph evaluation (and also supports manual capture).
    /// </summary>
    public sealed class ScreenshotExtension : IViewExtension
    {
        private static readonly TimeSpan AutoCaptureDebounce = TimeSpan.FromMilliseconds(750);

        private ViewLoadedParams loaded;
        private DynamoViewModel dynamoViewModel;
        private HomeWorkspaceModel attachedWorkspace;
        private MenuItem rootMenu;
        private MenuItem activeItem;
        private DispatcherTimer debounceTimer;
        private bool isActive;
        private bool isCapturing;

        public string UniqueId => "9B1C2E4F-7D3A-4E8B-9C12-4F5E6A7B8C03";
        public string Name => "3D Screenshot";

        public void Startup(ViewStartupParams viewStartupParams) { }

        public void Loaded(ViewLoadedParams viewLoadedParams)
        {
            loaded = viewLoadedParams;
            dynamoViewModel = loaded.DynamoWindow?.DataContext as DynamoViewModel;

            debounceTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle)
            {
                Interval = AutoCaptureDebounce,
            };
            debounceTimer.Tick += (s, e) =>
            {
                debounceTimer.Stop();
                if (isActive) CaptureNow(showErrors: false);
            };

            rootMenu = new MenuItem { Header = "3D Screenshot" };
            activeItem = new MenuItem
            {
                Header = "Active (Export JPG on Run)",
                IsCheckable = true,
                IsChecked = false,
            };
            activeItem.Click += (s, e) =>
            {
                isActive = activeItem.IsChecked;
                if (!isActive) debounceTimer.Stop();
                else AttachWorkspace(loaded?.CurrentWorkspaceModel as HomeWorkspaceModel);
            };

            var captureNow = new MenuItem { Header = "Capture Screenshot Now" };
            captureNow.Click += (s, e) => CaptureNow(showErrors: true);

            rootMenu.Items.Add(activeItem);
            rootMenu.Items.Add(captureNow);
            loaded.AddExtensionMenuItem(rootMenu);

            if (dynamoViewModel != null)
            {
                dynamoViewModel.PropertyChanged += OnDynamoViewModelPropertyChanged;
            }
            AttachWorkspace(loaded.CurrentWorkspaceModel as HomeWorkspaceModel);
        }

        public void Shutdown()
        {
            debounceTimer?.Stop();
            debounceTimer = null;
            if (dynamoViewModel != null)
            {
                dynamoViewModel.PropertyChanged -= OnDynamoViewModelPropertyChanged;
            }
            AttachWorkspace(null);
            loaded = null;
            dynamoViewModel = null;
            rootMenu = null;
            activeItem = null;
        }

        public void Dispose() => Shutdown();

        private void OnDynamoViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(DynamoViewModel.CurrentSpace))
            {
                AttachWorkspace(loaded?.CurrentWorkspaceModel as HomeWorkspaceModel);
            }
        }

        private void AttachWorkspace(HomeWorkspaceModel ws)
        {
            if (attachedWorkspace == ws) return;
            if (attachedWorkspace != null)
            {
                attachedWorkspace.EvaluationCompleted -= OnEvaluationCompleted;
            }
            attachedWorkspace = ws;
            if (attachedWorkspace != null)
            {
                attachedWorkspace.EvaluationCompleted += OnEvaluationCompleted;
            }
        }

        private void OnEvaluationCompleted(object sender, EvaluationCompletedEventArgs e)
        {
            if (!isActive || loaded?.DynamoWindow == null) return;
            loaded.DynamoWindow.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                if (!isActive || debounceTimer == null) return;
                // Coalesce rapid/automatic runs so File Explorer isn't flooded with new JPGs.
                debounceTimer.Stop();
                debounceTimer.Start();
            }));
        }

        private void CaptureNow(bool showErrors)
        {
            if (isCapturing) return;

            var ws = loaded?.CurrentWorkspaceModel as WorkspaceModel;
            var filePath = ws?.FileName;
            if (string.IsNullOrWhiteSpace(filePath))
            {
                if (showErrors)
                {
                    MessageBox.Show(loaded?.DynamoWindow, "Save the .dyn file first so the screenshot has a target directory.",
                        Name, MessageBoxButton.OK, MessageBoxImage.Information);
                }
                return;
            }

            var dir = Path.GetDirectoryName(filePath);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;

            var stem = Path.GetFileNameWithoutExtension(filePath);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
            var outPath = Path.Combine(dir, $"{stem}_{stamp}.jpg");

            var frame = CaptureFrame();
            if (frame == null)
            {
                if (showErrors)
                {
                    MessageBox.Show(loaded?.DynamoWindow, "Could not capture the 3D background preview.",
                        Name, MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                return;
            }

            frame.Freeze();
            isCapturing = true;
            Task.Run(() =>
            {
                try
                {
                    WriteJpgAtomic(frame, outPath);
                }
                catch
                {
                    // Ignore background write errors (e.g. folder deleted or read-only).
                }
                finally
                {
                    loaded?.DynamoWindow?.Dispatcher?.BeginInvoke(new Action(() => isCapturing = false));
                }
            });
        }

        private BitmapSource CaptureFrame()
        {
            // Prefer direct Viewport3DX capture (no intermediate file I/O on disk).
            var vp = FindBackgroundViewport(loaded?.DynamoWindow);
            if (vp != null && vp.ActualWidth > 0 && vp.ActualHeight > 0)
            {
                var dpi = VisualTreeHelper.GetDpi(vp);
                var w = Math.Max(1, (int)Math.Round(vp.ActualWidth * dpi.DpiScaleX));
                var h = Math.Max(1, (int)Math.Round(vp.ActualHeight * dpi.DpiScaleY));
                var rtb = new RenderTargetBitmap(w, h, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                rtb.Render(vp);
                return rtb;
            }

            if (dynamoViewModel != null)
            {
                var tempPng = Path.Combine(Path.GetTempPath(), $"plotter_shot_{Guid.NewGuid():N}.png");
                try
                {
                    var args = new ImageSaveEventArgs(tempPng);
                    dynamoViewModel.OnRequestSave3DImage(dynamoViewModel, args);
                    if (args.Success && File.Exists(tempPng))
                    {
                        using (var src = File.OpenRead(tempPng))
                        {
                            var decoder = BitmapDecoder.Create(src, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                            return decoder.Frames[0];
                        }
                    }
                }
                catch
                {
                    return null;
                }
                finally
                {
                    try { if (File.Exists(tempPng)) File.Delete(tempPng); } catch { }
                }
            }

            return null;
        }

        private static void WriteJpgAtomic(BitmapSource frame, string outPath)
        {
            var dir = Path.GetDirectoryName(outPath);
            var tempPath = Path.Combine(dir, $".~{Path.GetFileNameWithoutExtension(outPath)}.tmp");
            try
            {
                var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using (var fs = File.Create(tempPath))
                {
                    encoder.Save(fs);
                }
                File.Move(tempPath, outPath);
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }

        private Viewport3DX FindBackgroundViewport(DependencyObject root)
        {
            if (root == null) return null;
            if (root is Viewport3DX vp && ReferenceEquals(vp.DataContext, loaded?.BackgroundPreviewViewModel))
            {
                return vp;
            }
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var found = FindBackgroundViewport(VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }
    }
}
