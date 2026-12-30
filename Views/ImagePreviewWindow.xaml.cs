using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Data;
using Clipcat.Services;

namespace Clipcat.Views;

public partial class ImagePreviewWindow : Window
{
    private readonly Action<BitmapSource> _onCopy;
    private readonly Action<BitmapSource> _onSave;
    private string _saveFolderPath;
    private long _originalImageSizeBytes;
    private string _originalImageExtension;
    private BitmapSource _originalImage;
    private sealed record IncomingPhoto(BitmapSource Bitmap, long Size, string Extension, string? Folder);
    private IncomingPhoto? _waiting;
    private BitmapSource _orientedImage;
    private BitmapSource _previewImage;

    private double _zoom = 1.0;
    private double _fitZoom = 1.0;
    private const double MinZoom = 0.05;
    private const double MaxZoom = 16.0;

    private int _rotationDegrees;
    private bool _flipHorizontal;
    private bool _flipVertical;

    private bool _isPanning;
    private bool _isRightMousePanning;
    private System.Windows.Point _panStartPoint;
    private double _panStartHorizontalOffset;
    private double _panStartVerticalOffset;
    private bool _isApplyingZoom;

    private bool _isCropMode;
    private Int32Rect? _appliedCropSelection;
    private Int32Rect? _draftCropSelection;
    private bool _isCropDragging;
    private CropDragMode _cropDragMode;
    private System.Windows.Point _cropDragStartImagePoint;
    private Int32Rect _cropDragStartRect;
    private EditorToolMode _activeToolMode = EditorToolMode.None;
    private bool _isAnnotationDrawing;
    private System.Windows.Point _annotationStartPoint;
    private List<System.Windows.Point>? _activeStroke;
    private Int32Rect? _activeRectangle;
    private (System.Windows.Point Start, System.Windows.Point End)? _activeArrow;
    private int? _pendingTextLabelIndex;
    private bool _isTextLabelDragging;
    private bool _isThumbResizing;
    private System.Windows.Point _textDragStartPoint;
    private System.Windows.Point _textDragOriginalPosition;
    private System.Windows.Media.Color _currentStrokeColor = System.Windows.Media.Colors.White;
    private double _currentStrokeThickness = 2;
    private System.Windows.Media.Color _currentTextColor = System.Windows.Media.Colors.White;
    private double _currentTextSize = 16;
    private string _currentTextFontFamily = "Bahnschrift";
    private bool _isEraserDragging;
    private bool _hasPendingEraserUndo;
    private System.Windows.Point _lastErasePoint;
    private bool _textDragUndoCaptured;
    private int? _inlineEditingLabelIndex;
    private System.Windows.Controls.TextBox? _inlineTextEditor;
    private string _inlineEditorOriginalText = string.Empty;
    private readonly List<FontOption> _fontOptions = new();
    private System.Windows.Controls.TextBox? _fontSearchTextBox;
    private bool _suppressFontSearchUpdate;
    private bool _isUpdatingTextSizeText;

    private readonly List<AnnotationStroke> _annotationStrokes = new();
    private readonly List<AnnotationRectangle> _annotationRectangles = new();
    private readonly List<AnnotationArrow> _annotationArrows = new();
    private readonly List<AnnotationLabel> _annotationLabels = new();
    private readonly Stack<AnnotationSnapshot> _undoStack = new();
    private readonly Stack<AnnotationSnapshot> _redoStack = new();

    private const double HandleSize = 10;
    private const double HandleHitPadding = 8;
    private const int MinimumCropSize = 1;

    private enum CropDragMode
    {
        None,
        Create,
        Move,
        ResizeN,
        ResizeS,
        ResizeE,
        ResizeW,
        ResizeNE,
        ResizeNW,
        ResizeSE,
        ResizeSW
    }

    private enum EditorToolMode
    {
        None,
        Select,
        Pen,
        Rectangle,
        Arrow,
        Text,
        Eraser
    }

    private sealed class AnnotationStroke
    {
        public required List<System.Windows.Point> Points { get; init; }
        public required System.Windows.Media.Color Color { get; init; }
        public required double Thickness { get; init; }
    }

    private sealed class AnnotationRectangle
    {
        public required Int32Rect Rect { get; set; }
        public required System.Windows.Media.Color Color { get; init; }
        public required double Thickness { get; init; }
    }

    private sealed class AnnotationArrow
    {
        public required System.Windows.Point Start { get; set; }
        public required System.Windows.Point End { get; set; }
        public required System.Windows.Media.Color Color { get; init; }
        public required double Thickness { get; init; }
    }

    private sealed class AnnotationLabel
    {
        public required string Text { get; set; }
        public required System.Windows.Point Position { get; set; }
        public double Width { get; set; } = double.NaN;
        public double Height { get; set; } = double.NaN;
        public required System.Windows.Media.Color Color { get; set; }
        public required double FontSize { get; set; }
        public required string FontFamilyName { get; set; }
    }

    private sealed class AnnotationSnapshot
    {
        public required List<AnnotationStroke> Strokes { get; init; }
        public required List<AnnotationRectangle> Rectangles { get; init; }
        public required List<AnnotationArrow> Arrows { get; init; }
        public required List<AnnotationLabel> Labels { get; init; }
    }

    private sealed class FontOption
    {
        public required string Name { get; init; }
        public required System.Windows.Media.FontFamily FontFamily { get; init; }
    }

    public ImagePreviewWindow(
        BitmapSource imageSource,
        Action<BitmapSource> onCopy,
        Action<BitmapSource> onSave,
        string? saveFolderPath,
        long originalImageSizeBytes,
        string originalImageExtension)
    {
        InitializeComponent();
        WindowChromeSizingHelper.AttachTaskbarAwareMaximize(this);

        _originalImage = imageSource;
        _orientedImage = imageSource;
        _previewImage = imageSource;
        
        var diagonal = Math.Sqrt(Math.Pow(_previewImage.PixelWidth, 2) + Math.Pow(_previewImage.PixelHeight, 2));
        _currentTextSize = Math.Clamp(Math.Round(diagonal * 0.015), 14.0, 150.0);

        _onCopy = onCopy;
        _onSave = onSave;
        _saveFolderPath = ResolveSaveFolderPath(saveFolderPath);
        _originalImageSizeBytes = Math.Max(0, originalImageSizeBytes);
        _originalImageExtension = string.IsNullOrWhiteSpace(originalImageExtension)
            ? "UNKNOWN"
            : originalImageExtension.Trim().ToUpperInvariant();

        Loaded += OnLoaded;
        PreviewKeyDown += ImagePreviewWindow_OnPreviewKeyDown;
        PreviewMouseDown += ImagePreviewWindow_OnPreviewMouseDown;
    }

    internal void ReceivePhoto(BitmapSource bitmap, long size, string extension, string? folder)
    {
        // Keep only the newest arrival while the current edit is protected.
        _waiting = new IncomingPhoto(bitmap, size, extension, folder);
        if (_rotationDegrees != 0 || _flipHorizontal || _flipVertical ||
            _appliedCropSelection.HasValue || _draftCropSelection.HasValue || _isCropDragging ||
            _inlineTextEditor != null || _isAnnotationDrawing || _isTextLabelDragging || _isThumbResizing ||
            _annotationStrokes.Count + _annotationArrows.Count + _annotationLabels.Count + _annotationRectangles.Count > 0 ||
            _undoStack.Count > 0 || _redoStack.Count > 0)
        {
            CropStatusText.Visibility = Visibility.Collapsed;
            ShowLatestButton.Visibility = Visibility.Visible;
            SaveButton.Content = "Save & next";
            return;
        }
        ShowLatest();
    }

    private void ShowLatestButton_OnClick(object sender, RoutedEventArgs e) => ShowLatest();

    private void ShowLatest()
    {
        if (_waiting is not { } photo) return;
        _waiting = null;
        ShowLatestButton.Visibility = Visibility.Collapsed;
        CropStatusText.Visibility = Visibility.Visible;
        SaveButton.Content = "Save";
        EndInlineTextEdit(commit: false);
        _isPanning = _isRightMousePanning = _isCropMode = _isThumbResizing = false;
        ResetCropSelections();
        SetActiveTool(EditorToolMode.None);
        _annotationStrokes.Clear();
        _annotationRectangles.Clear();
        _annotationArrows.Clear();
        _annotationLabels.Clear();
        _undoStack.Clear();
        _redoStack.Clear();
        UpdateHistoryButtons();
        _rotationDegrees = 0;
        _flipHorizontal = _flipVertical = false;
        _originalImage = photo.Bitmap;
        _originalImageSizeBytes = photo.Size;
        _originalImageExtension = photo.Extension;
        _saveFolderPath = ResolveSaveFolderPath(photo.Folder);
        UpdateOrientedImage(resetView: true);
        UpdateImageExtensionText();
        UpdateImageSizeText();
        UpdateCropModeUI();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateOrientedImage(resetView: true);
        UpdateImageExtensionText();
        UpdateImageSizeText();
        UpdateStrokeOptionSelectionUi();
        InitializeTextFontOptions();
        UpdateTextOptionSelectionUi();
        UpdateCropModeUI();
    }

    private void InitializeTextFontOptions()
    {
        _fontOptions.Clear();

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var family in System.Windows.Media.Fonts.SystemFontFamilies.OrderBy(f => f.Source, StringComparer.OrdinalIgnoreCase))
        {
            var name = family.Source?.Trim();
            if (string.IsNullOrWhiteSpace(name) || !seenNames.Add(name))
            {
                continue;
            }

            _fontOptions.Add(new FontOption
            {
                Name = name,
                FontFamily = family
            });
        }

        TextFontFamilyComboBox.ItemsSource = _fontOptions;
        TextFontFamilyComboBox.Loaded -= TextFontFamilyComboBox_OnLoaded;
        TextFontFamilyComboBox.Loaded += TextFontFamilyComboBox_OnLoaded;
    }

    private void TextFontFamilyComboBox_OnLoaded(object sender, RoutedEventArgs e)
    {
        HookFontSearchTextBox();
        SelectCurrentFontInCombo(clearFilter: true);
    }

    private void HookFontSearchTextBox()
    {
        TextFontFamilyComboBox.ApplyTemplate();
        if (TextFontFamilyComboBox.Template.FindName("SearchTextBox", TextFontFamilyComboBox) is not System.Windows.Controls.TextBox textBox)
        {
            return;
        }

        if (!ReferenceEquals(_fontSearchTextBox, textBox) && _fontSearchTextBox is not null)
        {
            _fontSearchTextBox.TextChanged -= FontSearchTextBox_OnTextChanged;
            _fontSearchTextBox.KeyDown -= FontSearchTextBox_OnKeyDown;
        }

        _fontSearchTextBox = textBox;
        _fontSearchTextBox.TextChanged -= FontSearchTextBox_OnTextChanged;
        _fontSearchTextBox.TextChanged += FontSearchTextBox_OnTextChanged;
        _fontSearchTextBox.KeyDown -= FontSearchTextBox_OnKeyDown;
        _fontSearchTextBox.KeyDown += FontSearchTextBox_OnKeyDown;
    }

    private void FontSearchTextBox_OnKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter || e.Key == Key.Escape)
        {
            TextFontFamilyComboBox.IsDropDownOpen = false;
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void ImagePreviewWindow_OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && !IsDescendantOf(source, TextFontFamilyComboBox))
        {
            if (_inlineEditingLabelIndex.HasValue && _inlineTextEditor?.Parent is DependencyObject editorParent && IsDescendantOf(source, editorParent))
            {
                return;
            }

            if (_inlineEditingLabelIndex.HasValue && IsDescendantOf(source, TextOptionsPanel))
            {
                return;
            }

            Keyboard.ClearFocus();
        }
    }

    private static bool IsDescendantOf(DependencyObject child, DependencyObject ancestor)
    {
        var current = child;
        while (current != null)
        {
            if (ReferenceEquals(current, ancestor))
            {
                return true;
            }

            var parent = VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current);
            current = parent;
        }

        return false;
    }

    private void FontSearchTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressFontSearchUpdate)
        {
            return;
        }

        var view = CollectionViewSource.GetDefaultView(TextFontFamilyComboBox.ItemsSource);
        if (view == null)
        {
            return;
        }

        var query = _fontSearchTextBox?.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(query))
        {
            view.Filter = null;
            view.Refresh();
            return;
        }

        view.Filter = item => item is FontOption option && option.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
        view.Refresh();
        TextFontFamilyComboBox.IsDropDownOpen = true;
    }

    private void SelectCurrentFontInCombo(bool clearFilter)
    {
        if (_fontOptions.Count == 0)
        {
            return;
        }

        var selected = _fontOptions.FirstOrDefault(option =>
            string.Equals(option.Name, _currentTextFontFamily, StringComparison.OrdinalIgnoreCase))
            ?? _fontOptions[0];

        _currentTextFontFamily = selected.Name;

        _suppressFontSearchUpdate = true;
        TextFontFamilyComboBox.SelectedItem = selected;
        TextFontFamilyComboBox.Text = selected.Name;
        _suppressFontSearchUpdate = false;

        if (!clearFilter)
        {
            return;
        }

        var view = CollectionViewSource.GetDefaultView(TextFontFamilyComboBox.ItemsSource);
        view?.Refresh();
        if (view != null)
        {
            view.Filter = null;
            view.Refresh();
        }
    }

    private void UpdateOrientedImage(bool resetView)
    {
        _orientedImage = BuildOrientedBitmap(_originalImage, _rotationDegrees, _flipHorizontal, _flipVertical);
        _appliedCropSelection = SanitizeSelection(_appliedCropSelection);
        _draftCropSelection = SanitizeSelection(_draftCropSelection);
        UpdateImageResolutionText();
        RefreshPreviewImage(resetView);
    }

    private void RefreshPreviewImage(bool resetView)
    {
        _previewImage = BuildPreviewBitmap();
        PreviewImage.Source = _previewImage;

        if (resetView)
        {
            RefitToViewport();
        }
        else
        {
            ApplyZoom(ClampZoom(_zoom), keepViewportCenter: true);
        }

        UpdateCropOverlay();
    }

    private BitmapSource BuildPreviewBitmap()
    {
        if (_isCropMode)
        {
            return _orientedImage;
        }

        if (_appliedCropSelection is not Int32Rect selection)
        {
            return _orientedImage;
        }

        return BuildCroppedBitmap(_orientedImage, selection) ?? _orientedImage;
    }

    private static BitmapSource BuildOrientedBitmap(BitmapSource source, int rotationDegrees, bool flipHorizontal, bool flipVertical)
    {
        var width = source.PixelWidth;
        var height = source.PixelHeight;

        var transformGroup = new TransformGroup();
        if (flipHorizontal)
        {
            transformGroup.Children.Add(new ScaleTransform(-1, 1));
        }
        if (flipVertical)
        {
            transformGroup.Children.Add(new ScaleTransform(1, -1));
        }
        if (rotationDegrees != 0)
        {
            transformGroup.Children.Add(new RotateTransform(rotationDegrees));
        }

        var matrix = transformGroup.Value;
        var bounds = Rect.Transform(new Rect(0, 0, width, height), matrix);

        var drawTransform = new TransformGroup();
        drawTransform.Children.Add(new MatrixTransform(matrix));
        drawTransform.Children.Add(new TranslateTransform(-bounds.X, -bounds.Y));

        var renderWidth = Math.Max(1, (int)Math.Ceiling(bounds.Width));
        var renderHeight = Math.Max(1, (int)Math.Ceiling(bounds.Height));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(drawTransform);
            dc.DrawImage(source, new Rect(0, 0, width, height));
            dc.Pop();
        }

        var dpiX = source.DpiX > 0 ? source.DpiX : 96;
        var dpiY = source.DpiY > 0 ? source.DpiY : 96;
        var rendered = new RenderTargetBitmap(renderWidth, renderHeight, dpiX, dpiY, PixelFormats.Pbgra32);
        rendered.Render(visual);
        rendered.Freeze();
        return rendered;
    }

    private void RefitToViewport()
    {
        if (_previewImage.PixelWidth <= 0 || _previewImage.PixelHeight <= 0)
        {
            return;
        }

        var viewportWidth = PreviewScrollViewer.ActualWidth;
        var viewportHeight = PreviewScrollViewer.ActualHeight;
        
        if (viewportWidth <= 0 || viewportHeight <= 0)
        {
            Dispatcher.BeginInvoke(new Action(RefitToViewport), System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }

        var fitX = viewportWidth / _previewImage.PixelWidth;
        var fitY = viewportHeight / _previewImage.PixelHeight;
        _fitZoom = ClampZoom(Math.Min(fitX, fitY) * 0.95);
        ApplyZoom(_fitZoom, keepViewportCenter: false);
        PreviewScrollViewer.ScrollToHorizontalOffset(0);
        PreviewScrollViewer.ScrollToVerticalOffset(0);
    }

    private void ApplyZoom(double newZoom, bool keepViewportCenter)
    {
        if (_previewImage.PixelWidth <= 0 || _previewImage.PixelHeight <= 0)
        {
            return;
        }

        var targetZoom = ClampZoom(newZoom);
        var expectedWidth = _previewImage.PixelWidth * targetZoom;
        var expectedHeight = _previewImage.PixelHeight * targetZoom;
        var widthMatches = !double.IsNaN(PreviewImage.Width) && Math.Abs(PreviewImage.Width - expectedWidth) < 0.01;
        var heightMatches = !double.IsNaN(PreviewImage.Height) && Math.Abs(PreviewImage.Height - expectedHeight) < 0.01;
        if (Math.Abs(targetZoom - _zoom) < 0.0001 && widthMatches && heightMatches)
        {
            UpdateZoomText();
            return;
        }

        _isApplyingZoom = true;
        try
        {
            double centerX = 0;
            double centerY = 0;
            if (keepViewportCenter && _zoom > 0)
            {
                centerX = (PreviewScrollViewer.HorizontalOffset + PreviewScrollViewer.ViewportWidth / 2.0) / _zoom;
                centerY = (PreviewScrollViewer.VerticalOffset + PreviewScrollViewer.ViewportHeight / 2.0) / _zoom;
            }

            _zoom = targetZoom;
            
            // To zoom using Stretch=Uniform, we literally provide the exact pixel size multiplied by zoom
            // and the ScrollViewer will allow panning.
            PreviewImage.Width = _previewImage.PixelWidth * _zoom;
            PreviewImage.Height = _previewImage.PixelHeight * _zoom;
            CropOverlayCanvas.Width = PreviewImage.Width;
            CropOverlayCanvas.Height = PreviewImage.Height;

            if (keepViewportCenter)
            {
                var newOffsetX = centerX * _zoom - PreviewScrollViewer.ViewportWidth / 2.0;
                var newOffsetY = centerY * _zoom - PreviewScrollViewer.ViewportHeight / 2.0;
                PreviewScrollViewer.ScrollToHorizontalOffset(Math.Max(0, newOffsetX));
                PreviewScrollViewer.ScrollToVerticalOffset(Math.Max(0, newOffsetY));
            }

            UpdateZoomText();
            UpdateCropOverlay();
        }
        finally
        {
            _isApplyingZoom = false;
        }
    }

    private static double ClampZoom(double value) => Math.Max(MinZoom, Math.Min(MaxZoom, value));

    private void UpdateZoomText()
    {
        ZoomInfoText.Text = $"Zoom {(int)Math.Round(_zoom * 100)}%";
    }

    private void UpdateImageResolutionText()
    {
        if (_orientedImage.PixelWidth > 0 && _orientedImage.PixelHeight > 0)
        {
            ImageResolutionText.Text = $"{_orientedImage.PixelWidth}x{_orientedImage.PixelHeight}";
            return;
        }

        ImageResolutionText.Text = "N/A";
    }

    private void UpdateImageSizeText()
    {
        ImageSizeText.Text = FormatBytes(_originalImageSizeBytes);
    }

    private void UpdateImageExtensionText()
    {
        ImageExtensionText.Text = _originalImageExtension;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
        {
            return "N/A";
        }

        var units = new[] { "B", "KB", "MB", "GB" };
        double value = bytes;
        var unitIndex = 0;

        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        var precision = unitIndex == 0 ? 0 : (value >= 10 ? 1 : 2);
        return $"{value.ToString($"F{precision}")} {units[unitIndex]}";
    }

    private BitmapSource BuildOutputBitmap()
    {
        if (_orientedImage.PixelWidth <= 0 || _orientedImage.PixelHeight <= 0)
        {
            return _orientedImage;
        }

        var withAnnotations = RenderAnnotationsOnBitmap(_orientedImage);

        if (_appliedCropSelection is not Int32Rect selection)
        {
            return withAnnotations;
        }

        if (selection.Width <= 0 || selection.Height <= 0)
        {
            return withAnnotations;
        }

        return BuildCroppedBitmap(withAnnotations, selection) ?? withAnnotations;
    }

    private BitmapSource RenderAnnotationsOnBitmap(BitmapSource source)
    {
        if (_annotationStrokes.Count == 0 && _annotationRectangles.Count == 0 && _annotationArrows.Count == 0 && _annotationLabels.Count == 0)
        {
            return source;
        }

        var dpiX = source.DpiX > 0 ? source.DpiX : 96;
        var dpiY = source.DpiY > 0 ? source.DpiY : 96;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(source, new Rect(0, 0, source.PixelWidth, source.PixelHeight));
            DrawAnnotationsToDrawingContext(dc, 1.0);
        }

        var rendered = new RenderTargetBitmap(source.PixelWidth, source.PixelHeight, dpiX, dpiY, PixelFormats.Pbgra32);
        rendered.Render(visual);
        rendered.Freeze();
        return rendered;
    }

    private BitmapSource? BuildCroppedBitmap(BitmapSource source, Int32Rect selection)
    {
        var clampedSelection = ClampRectToImage(selection);
        if (clampedSelection.Width <= 0 || clampedSelection.Height <= 0)
        {
            return null;
        }

        var cropped = new CroppedBitmap(source, clampedSelection);
        cropped.Freeze();
        return cropped;
    }

    private Int32Rect? SanitizeSelection(Int32Rect? selection)
    {
        if (selection is not Int32Rect rect)
        {
            return null;
        }

        var clamped = ClampRectToImage(rect);
        if (clamped.Width <= 0 || clamped.Height <= 0)
        {
            return null;
        }

        return clamped;
    }

    private void CropModeButton_OnClick(object sender, RoutedEventArgs e)
    {
        SetActiveTool(EditorToolMode.None);
        _isCropDragging = false;
        _cropDragMode = CropDragMode.None;
        PreviewScrollViewer.ReleaseMouseCapture();

        if (_isCropMode)
        {
            CancelCropChangesAndExitCropMode();
            return;
        }

        _isCropMode = true;
        _draftCropSelection = _appliedCropSelection;
        _isCropDragging = false;
        _cropDragMode = CropDragMode.None;
        PreviewScrollViewer.ReleaseMouseCapture();
        RefreshPreviewImage(resetView: false);
        UpdateCropModeUI();
    }

    private void ConfirmCropButton_OnClick(object sender, RoutedEventArgs e)
    {
        _isCropDragging = false;
        _cropDragMode = CropDragMode.None;
        PreviewScrollViewer.ReleaseMouseCapture();

        if (!_isCropMode)
        {
            return;
        }

        if (_draftCropSelection.HasValue)
        {
            _appliedCropSelection = SanitizeSelection(_draftCropSelection);
        }
        else
        {
            // Deselect + confirm means clear existing crop and return to full image.
            _appliedCropSelection = null;
        }

        _draftCropSelection = null;
        _isCropDragging = false;
        _cropDragMode = CropDragMode.None;
        _isCropMode = false;
        PreviewScrollViewer.ReleaseMouseCapture();
        RefreshPreviewImage(resetView: false);
        UpdateCropModeUI();
    }

    private void CancelCropButton_OnClick(object sender, RoutedEventArgs e)
    {
        _isCropDragging = false;
        _cropDragMode = CropDragMode.None;
        PreviewScrollViewer.ReleaseMouseCapture();
        ClearDraftCropSelection();
    }

    private void CancelCropChangesAndExitCropMode()
    {
        _isCropMode = false;
        _draftCropSelection = null;
        _isCropDragging = false;
        _cropDragMode = CropDragMode.None;
        PreviewScrollViewer.ReleaseMouseCapture();
        RefreshPreviewImage(resetView: false);
        UpdateCropModeUI();
    }

    private void ClearDraftCropSelection()
    {
        _draftCropSelection = null;
        _isCropDragging = false;
        _cropDragMode = CropDragMode.None;
        PreviewScrollViewer.ReleaseMouseCapture();
        UpdateCropModeUI();
    }

    private void SelectToolButton_OnClick(object sender, RoutedEventArgs e)
    {
        ToggleTool(EditorToolMode.Select);
    }

    private void PenToolButton_OnClick(object sender, RoutedEventArgs e)
    {
        ToggleTool(EditorToolMode.Pen);
    }

    private void RectangleToolButton_OnClick(object sender, RoutedEventArgs e)
    {
        ToggleTool(EditorToolMode.Rectangle);
    }

    private void ArrowToolButton_OnClick(object sender, RoutedEventArgs e)
    {
        ToggleTool(EditorToolMode.Arrow);
    }

    private void TextToolButton_OnClick(object sender, RoutedEventArgs e)
    {
        ToggleTool(EditorToolMode.Text);
    }

    private void EraserToolButton_OnClick(object sender, RoutedEventArgs e)
    {
        ToggleTool(EditorToolMode.Eraser);
    }

    private void ClearAnnotationsButton_OnClick(object sender, RoutedEventArgs e)
    {
        ClearAnnotations();
        CropStatusText.Text = "Annotations cleared.";
        UpdateCropOverlay();
    }

    private void CopyButton_OnClick(object sender, RoutedEventArgs e)
    {
        _onCopy(BuildOutputBitmap());
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_waiting is not null)
            {
                EndInlineTextEdit(commit: true);
                if (_isCropMode && _draftCropSelection.HasValue)
                    ConfirmCropButton_OnClick(sender, e);
            }
            _onSave(BuildOutputBitmap());
            ShowLatest();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            System.Windows.MessageBox.Show(this, ex.Message, "Could not save photo", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenFolderButton_OnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_saveFolderPath);
            Process.Start(new ProcessStartInfo
            {
                FileName = _saveFolderPath,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                $"Unable to open save folder.\n{ex.Message}",
                "Clipcat",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
        }
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ZoomOutButton_OnClick(object sender, RoutedEventArgs e)
    {
        ApplyZoom(_zoom / 1.2, keepViewportCenter: true);
    }

    private void ZoomInButton_OnClick(object sender, RoutedEventArgs e)
    {
        ApplyZoom(_zoom * 1.2, keepViewportCenter: true);
    }

    private void FitButton_OnClick(object sender, RoutedEventArgs e)
    {
        RefitToViewport();
    }

    private void RotateLeftButton_OnClick(object sender, RoutedEventArgs e)
    {
        _rotationDegrees = (_rotationDegrees + 270) % 360;
        ResetCropSelections();
        ClearAnnotations();
        UpdateOrientedImage(resetView: true);
    }

    private void RotateRightButton_OnClick(object sender, RoutedEventArgs e)
    {
        _rotationDegrees = (_rotationDegrees + 90) % 360;
        ResetCropSelections();
        ClearAnnotations();
        UpdateOrientedImage(resetView: true);
    }

    private void FlipHorizontalButton_OnClick(object sender, RoutedEventArgs e)
    {
        _flipHorizontal = !_flipHorizontal;
        ResetCropSelections();
        ClearAnnotations();
        UpdateOrientedImage(resetView: true);
    }

    private void FlipVerticalButton_OnClick(object sender, RoutedEventArgs e)
    {
        _flipVertical = !_flipVertical;
        ResetCropSelections();
        ClearAnnotations();
        UpdateOrientedImage(resetView: true);
    }

    private void ResetCropSelections()
    {
        _appliedCropSelection = null;
        _draftCropSelection = null;
        _isCropDragging = false;
        _cropDragMode = CropDragMode.None;
    }

    private void PreviewScrollViewer_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isApplyingZoom)
        {
            return;
        }

        if (Math.Abs(_zoom - _fitZoom) < 0.0001)
        {
            RefitToViewport();
        }

        UpdateCropOverlay();
    }

    private void PreviewScrollViewer_OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        UpdateCropOverlay();
    }

    private void PreviewScrollViewer_OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta > 0)
        {
            ApplyZoom(_zoom * 1.1, keepViewportCenter: true);
        }
        else if (e.Delta < 0)
        {
            ApplyZoom(_zoom / 1.1, keepViewportCenter: true);
        }
        e.Handled = true; // Prevent default scrolling
    }

    private void PreviewScrollViewer_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Don't hijack the click if the user is clicking on the scrollbars
        if (e.OriginalSource is DependencyObject source)
        {
            if (IsDescendantOfScrollBar(source))
            {
                return;
            }

            if (_inlineEditingLabelIndex.HasValue && _inlineTextEditor?.Parent is DependencyObject editorParent && IsDescendantOf(source, editorParent))
            {
                return;
            }
        }

        EndInlineTextEdit(commit: true);

        if (_isCropMode)
        {
            var imagePoint = ViewerPointToImagePoint(e.GetPosition(PreviewScrollViewer));
            var mode = GetCropDragModeAtPoint(imagePoint);

            _isCropDragging = true;
            _cropDragMode = mode;
            _cropDragStartImagePoint = imagePoint;

            if (_draftCropSelection.HasValue)
            {
                _cropDragStartRect = _draftCropSelection.Value;
            }

            if (mode == CropDragMode.Create)
            {
                _draftCropSelection = NormalizeAndClampRect(imagePoint, imagePoint);
            }

            PreviewScrollViewer.CaptureMouse();
            UpdateCropOverlay();
            e.Handled = true;
            return;
        }

        if (_activeToolMode != EditorToolMode.None)
        {
            var imagePoint = ViewerPointToImagePoint(e.GetPosition(PreviewScrollViewer));

            if (_activeToolMode == EditorToolMode.Text || _activeToolMode == EditorToolMode.Select)
            {
                var hitIndex = FindTextLabelIndexAtPoint(imagePoint);
                if (hitIndex.HasValue)
                {
                    if (e.ClickCount == 2)
                    {
                        BeginInlineTextEdit(hitIndex.Value, selectAll: true);
                    }
                    else if (_activeToolMode == EditorToolMode.Select)
                    {
                        _pendingTextLabelIndex = hitIndex;
                        _textDragStartPoint = imagePoint;
                        _textDragOriginalPosition = _annotationLabels[hitIndex.Value].Position;
                        _isTextLabelDragging = false;
                        PreviewScrollViewer.CaptureMouse();
                    }
                }
                else if (_activeToolMode == EditorToolMode.Text)
                {
                    _isAnnotationDrawing = true;
                    _annotationStartPoint = imagePoint;
                    _activeRectangle = NormalizeAndClampRect(imagePoint, imagePoint);
                    PreviewScrollViewer.CaptureMouse();
                }
                else
                {
                    EndInlineTextEdit(commit: true);
                }
                e.Handled = true;
                return;
            }

            if (_activeToolMode == EditorToolMode.Eraser)
            {
                _isEraserDragging = true;
                _hasPendingEraserUndo = false;
                _lastErasePoint = imagePoint;
                if (EraseNearestAnnotation(imagePoint, captureUndo: true))
                {
                    _hasPendingEraserUndo = true;
                }
                PreviewScrollViewer.Cursor = System.Windows.Input.Cursors.Hand;
                PreviewScrollViewer.CaptureMouse();
                UpdateCropOverlay();
                e.Handled = true;
                return;
            }

            _isAnnotationDrawing = true;
            _annotationStartPoint = imagePoint;

            if (_activeToolMode == EditorToolMode.Pen)
            {
                _activeStroke = new List<System.Windows.Point> { imagePoint };
            }
            else if (_activeToolMode == EditorToolMode.Arrow)
            {
                _activeArrow = (imagePoint, imagePoint);
            }
            else if (_activeToolMode == EditorToolMode.Rectangle)
            {
                _activeRectangle = NormalizeAndClampRect(imagePoint, imagePoint);
            }

            PreviewScrollViewer.CaptureMouse();
            e.Handled = true;
            return;
        }

        _isPanning = true;
        _isRightMousePanning = false;
        _panStartPoint = e.GetPosition(PreviewScrollViewer);
        _panStartHorizontalOffset = PreviewScrollViewer.HorizontalOffset;
        _panStartVerticalOffset = PreviewScrollViewer.VerticalOffset;
        PreviewScrollViewer.CaptureMouse();
    }

    private void PreviewScrollViewer_OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source)
        {
            if (IsDescendantOfScrollBar(source))
            {
                return;
            }

            if (_inlineEditingLabelIndex.HasValue && _inlineTextEditor?.Parent is DependencyObject editorParent && IsDescendantOf(source, editorParent))
            {
                return;
            }
        }

        EndInlineTextEdit(commit: true);

        _isAnnotationDrawing = false;
        _activeStroke = null;
        _activeRectangle = null;
        _activeArrow = null;
        _pendingTextLabelIndex = null;
        _isTextLabelDragging = false;
        _textDragUndoCaptured = false;
        _isEraserDragging = false;
        _hasPendingEraserUndo = false;

        _isPanning = true;
        _isRightMousePanning = true;
        _panStartPoint = e.GetPosition(PreviewScrollViewer);
        _panStartHorizontalOffset = PreviewScrollViewer.HorizontalOffset;
        _panStartVerticalOffset = PreviewScrollViewer.VerticalOffset;
        PreviewScrollViewer.CaptureMouse();
        PreviewScrollViewer.Cursor = System.Windows.Input.Cursors.SizeAll;
        e.Handled = true;
    }

    private void PreviewScrollViewer_OnPreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPanning || !_isRightMousePanning)
        {
            return;
        }

        _isPanning = false;
        _isRightMousePanning = false;
        PreviewScrollViewer.ReleaseMouseCapture();
        PreviewScrollViewer.Cursor = _isCropMode ? System.Windows.Input.Cursors.Cross : GetCursorForTool(_activeToolMode);
        e.Handled = true;
    }

    private static bool IsDescendantOfScrollBar(DependencyObject element)
    {
        while (element != null)
        {
            if (element is System.Windows.Controls.Primitives.ScrollBar)
            {
                return true;
            }
            element = VisualTreeHelper.GetParent(element);
        }
        return false;
    }

    private void PreviewScrollViewer_OnPreviewMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        var viewerPoint = e.GetPosition(PreviewScrollViewer);

        if (_isPanning)
        {
            var panButtonState = _isRightMousePanning ? e.RightButton : e.LeftButton;
            if (panButtonState != MouseButtonState.Pressed)
            {
                _isPanning = false;
                _isRightMousePanning = false;
                PreviewScrollViewer.ReleaseMouseCapture();
                PreviewScrollViewer.Cursor = _isCropMode ? System.Windows.Input.Cursors.Cross : GetCursorForTool(_activeToolMode);
                return;
            }

            var panDelta = viewerPoint - _panStartPoint;
            PreviewScrollViewer.ScrollToHorizontalOffset(Math.Max(0, _panStartHorizontalOffset - panDelta.X));
            PreviewScrollViewer.ScrollToVerticalOffset(Math.Max(0, _panStartVerticalOffset - panDelta.Y));
            PreviewScrollViewer.Cursor = System.Windows.Input.Cursors.SizeAll;
            e.Handled = true;
            return;
        }

        if (_isCropMode)
        {
            if (_isCropDragging && e.LeftButton != MouseButtonState.Pressed)
            {
                _isCropDragging = false;
                _cropDragMode = CropDragMode.None;
                PreviewScrollViewer.ReleaseMouseCapture();
            }

            var imagePoint = ViewerPointToImagePoint(viewerPoint);

            if (_isCropDragging)
            {
                ApplyCropDrag(imagePoint);
                UpdateCropOverlay();
            }
            else
            {
                UpdateCropCursor(GetCropDragModeAtPoint(imagePoint));
            }

            return;
        }

        if (_activeToolMode != EditorToolMode.None)
        {
            var imagePoint = ViewerPointToImagePoint(viewerPoint);

            if (_pendingTextLabelIndex.HasValue)
            {
                var label = _annotationLabels[_pendingTextLabelIndex.Value];
                var labelDelta = imagePoint - _textDragStartPoint;
                if (!_isTextLabelDragging && (Math.Abs(labelDelta.X) > 2 || Math.Abs(labelDelta.Y) > 2))
                {
                    _isTextLabelDragging = true;
                    if (!_textDragUndoCaptured)
                    {
                        PushUndoSnapshot();
                        ClearRedoHistory();
                        _textDragUndoCaptured = true;
                    }
                }

                if (_isTextLabelDragging)
                {
                    label.Position = ClampPointToImage(new System.Windows.Point(
                        _textDragOriginalPosition.X + labelDelta.X,
                        _textDragOriginalPosition.Y + labelDelta.Y));
                    UpdateCropOverlay();
                }

                PreviewScrollViewer.Cursor = System.Windows.Input.Cursors.SizeAll;
                return;
            }

            if (_activeToolMode == EditorToolMode.Eraser)
            {
                if (_isEraserDragging && e.LeftButton == MouseButtonState.Pressed)
                {
                    var dragDistance = Distance(imagePoint, _lastErasePoint);
                    var minStep = _zoom > 0 ? 10.0 / _zoom : 10.0;
                    if (dragDistance >= minStep)
                    {
                        if (EraseNearestAnnotation(imagePoint, captureUndo: !_hasPendingEraserUndo))
                        {
                            _hasPendingEraserUndo = true;
                            UpdateCropOverlay();
                        }
                        _lastErasePoint = imagePoint;
                    }
                }
                else if (_isEraserDragging && e.LeftButton != MouseButtonState.Pressed)
                {
                    _isEraserDragging = false;
                    _hasPendingEraserUndo = false;
                    PreviewScrollViewer.ReleaseMouseCapture();
                }

                PreviewScrollViewer.Cursor = System.Windows.Input.Cursors.Hand;
                return;
            }

            if (_isAnnotationDrawing)
            {
                switch (_activeToolMode)
                {
                    case EditorToolMode.Pen when _activeStroke is not null:
                        _activeStroke.Add(imagePoint);
                        break;
                    case EditorToolMode.Rectangle:
                    case EditorToolMode.Text:
                        _activeRectangle = NormalizeAndClampRect(_annotationStartPoint, imagePoint);
                        break;
                    case EditorToolMode.Arrow:
                        _activeArrow = (_annotationStartPoint, imagePoint);
                        break;
                }

                UpdateCropOverlay();
            }

            PreviewScrollViewer.Cursor = GetCursorForTool(_activeToolMode);
            return;
        }

        return;
    }

    private void PreviewScrollViewer_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isCropMode && _isCropDragging)
        {
            _isCropDragging = false;
            _cropDragMode = CropDragMode.None;
            PreviewScrollViewer.ReleaseMouseCapture();
            UpdateCropOverlay();
            UpdateCropCursor(GetCropDragModeAtPoint(ViewerPointToImagePoint(e.GetPosition(PreviewScrollViewer))));
            return;
        }

        if (_isAnnotationDrawing)
        {
            _isAnnotationDrawing = false;

            if (_activeToolMode == EditorToolMode.Pen && _activeStroke is not null && _activeStroke.Count > 1)
            {
                PushUndoSnapshot();
                ClearRedoHistory();
                _annotationStrokes.Add(new AnnotationStroke
                {
                    Points = new List<System.Windows.Point>(_activeStroke),
                    Color = _currentStrokeColor,
                    Thickness = _currentStrokeThickness
                });
            }
            else if (_activeToolMode == EditorToolMode.Rectangle && _activeRectangle.HasValue && _activeRectangle.Value.Width > 0 && _activeRectangle.Value.Height > 0)
            {
                PushUndoSnapshot();
                ClearRedoHistory();
                _annotationRectangles.Add(new AnnotationRectangle
                {
                    Rect = _activeRectangle.Value,
                    Color = _currentStrokeColor,
                    Thickness = _currentStrokeThickness
                });
            }
            else if (_activeToolMode == EditorToolMode.Text && _activeRectangle.HasValue)
            {
                var w = _activeRectangle.Value.Width > 5 ? _activeRectangle.Value.Width : double.NaN;
                var h = _activeRectangle.Value.Height > 5 ? _activeRectangle.Value.Height : double.NaN;
                AddTextAnnotation(new System.Windows.Point(_activeRectangle.Value.X, _activeRectangle.Value.Y), w, h);
            }
            else if (_activeToolMode == EditorToolMode.Arrow && _activeArrow.HasValue)
            {
                PushUndoSnapshot();
                ClearRedoHistory();
                _annotationArrows.Add(new AnnotationArrow
                {
                    Start = _activeArrow.Value.Start,
                    End = _activeArrow.Value.End,
                    Color = _currentStrokeColor,
                    Thickness = _currentStrokeThickness
                });
            }

            _activeStroke = null;
            _activeRectangle = null;
            _activeArrow = null;
            PreviewScrollViewer.ReleaseMouseCapture();
            UpdateCropOverlay();
            e.Handled = true;
            return;
        }

        if (_isEraserDragging)
        {
            _isEraserDragging = false;
            _hasPendingEraserUndo = false;
            PreviewScrollViewer.ReleaseMouseCapture();
            e.Handled = true;
            return;
        }

        if (_pendingTextLabelIndex.HasValue)
        {
            var labelIndex = _pendingTextLabelIndex.Value;
            _pendingTextLabelIndex = null;
            PreviewScrollViewer.ReleaseMouseCapture();

            _isTextLabelDragging = false;
            _textDragUndoCaptured = false;
            UpdateCropOverlay();
            e.Handled = true;
            return;
        }

        if (!_isPanning)
        {
            return;
        }

        _isPanning = false;
        _isRightMousePanning = false;
        PreviewScrollViewer.ReleaseMouseCapture();
    }

    private void PreviewScrollViewer_OnLostMouseCapture(object sender, System.Windows.Input.MouseEventArgs e)
    {
        _isCropDragging = false;
        _cropDragMode = CropDragMode.None;
        _isPanning = false;
        _isRightMousePanning = false;
        _isAnnotationDrawing = false;
        _isEraserDragging = false;
        _hasPendingEraserUndo = false;
        _pendingTextLabelIndex = null;
        _isTextLabelDragging = false;
        _textDragUndoCaptured = false;
    }

    private System.Windows.Point ViewerPointToImagePoint(System.Windows.Point viewerPoint)
    {
        if (_zoom <= 0)
        {
            return new System.Windows.Point(0, 0);
        }

        // Use actual visual transform instead of manual offset math to avoid jitter
        // when scrollbars/viewport insets change while drawing.
        var imageSpacePoint = PreviewScrollViewer.TranslatePoint(viewerPoint, PreviewImage);
        var x = imageSpacePoint.X / _zoom;
        var y = imageSpacePoint.Y / _zoom;
        return new System.Windows.Point(
            Math.Max(0, Math.Min(_orientedImage.PixelWidth, x)),
            Math.Max(0, Math.Min(_orientedImage.PixelHeight, y)));
    }

    private CropDragMode GetCropDragModeAtPoint(System.Windows.Point imagePoint)
    {
        if (!_draftCropSelection.HasValue)
        {
            return CropDragMode.Create;
        }

        var selection = _draftCropSelection.Value;
        var tolerance = (_zoom > 0 ? HandleHitPadding / _zoom : HandleHitPadding);

        var left = selection.X;
        var top = selection.Y;
        var right = selection.X + selection.Width;
        var bottom = selection.Y + selection.Height;

        var nearLeft = Math.Abs(imagePoint.X - left) <= tolerance;
        var nearRight = Math.Abs(imagePoint.X - right) <= tolerance;
        var nearTop = Math.Abs(imagePoint.Y - top) <= tolerance;
        var nearBottom = Math.Abs(imagePoint.Y - bottom) <= tolerance;

        if (nearLeft && nearTop)
        {
            return CropDragMode.ResizeNW;
        }
        if (nearRight && nearTop)
        {
            return CropDragMode.ResizeNE;
        }
        if (nearLeft && nearBottom)
        {
            return CropDragMode.ResizeSW;
        }
        if (nearRight && nearBottom)
        {
            return CropDragMode.ResizeSE;
        }
        if (nearTop && imagePoint.X >= left - tolerance && imagePoint.X <= right + tolerance)
        {
            return CropDragMode.ResizeN;
        }
        if (nearBottom && imagePoint.X >= left - tolerance && imagePoint.X <= right + tolerance)
        {
            return CropDragMode.ResizeS;
        }
        if (nearLeft && imagePoint.Y >= top - tolerance && imagePoint.Y <= bottom + tolerance)
        {
            return CropDragMode.ResizeW;
        }
        if (nearRight && imagePoint.Y >= top - tolerance && imagePoint.Y <= bottom + tolerance)
        {
            return CropDragMode.ResizeE;
        }

        if (imagePoint.X >= left && imagePoint.X <= right && imagePoint.Y >= top && imagePoint.Y <= bottom)
        {
            return CropDragMode.Move;
        }

        return CropDragMode.Create;
    }

    private void ApplyCropDrag(System.Windows.Point imagePoint)
    {
        switch (_cropDragMode)
        {
            case CropDragMode.Create:
                _draftCropSelection = NormalizeAndClampRect(_cropDragStartImagePoint, imagePoint);
                break;
            case CropDragMode.Move:
                if (!_draftCropSelection.HasValue)
                {
                    return;
                }
                var moveDx = imagePoint.X - _cropDragStartImagePoint.X;
                var moveDy = imagePoint.Y - _cropDragStartImagePoint.Y;
                _draftCropSelection = MoveRect(_cropDragStartRect, moveDx, moveDy);
                break;
            case CropDragMode.ResizeN:
            case CropDragMode.ResizeS:
            case CropDragMode.ResizeE:
            case CropDragMode.ResizeW:
            case CropDragMode.ResizeNE:
            case CropDragMode.ResizeNW:
            case CropDragMode.ResizeSE:
            case CropDragMode.ResizeSW:
                if (!_draftCropSelection.HasValue)
                {
                    return;
                }
                _draftCropSelection = ResizeRect(_cropDragStartRect, imagePoint, _cropDragMode);
                break;
        }
    }

    private Int32Rect MoveRect(Int32Rect rect, double dx, double dy)
    {
        var x = (int)Math.Round(rect.X + dx);
        var y = (int)Math.Round(rect.Y + dy);

        x = Math.Max(0, Math.Min(_orientedImage.PixelWidth - rect.Width, x));
        y = Math.Max(0, Math.Min(_orientedImage.PixelHeight - rect.Height, y));

        return new Int32Rect(x, y, rect.Width, rect.Height);
    }

    private Int32Rect ResizeRect(Int32Rect startRect, System.Windows.Point imagePoint, CropDragMode mode)
    {
        double left = startRect.X;
        double top = startRect.Y;
        double right = startRect.X + startRect.Width;
        double bottom = startRect.Y + startRect.Height;

        var x = imagePoint.X;
        var y = imagePoint.Y;

        if (mode is CropDragMode.ResizeW or CropDragMode.ResizeNW or CropDragMode.ResizeSW)
        {
            left = Math.Min(x, right - MinimumCropSize);
        }
        if (mode is CropDragMode.ResizeE or CropDragMode.ResizeNE or CropDragMode.ResizeSE)
        {
            right = Math.Max(x, left + MinimumCropSize);
        }
        if (mode is CropDragMode.ResizeN or CropDragMode.ResizeNW or CropDragMode.ResizeNE)
        {
            top = Math.Min(y, bottom - MinimumCropSize);
        }
        if (mode is CropDragMode.ResizeS or CropDragMode.ResizeSW or CropDragMode.ResizeSE)
        {
            bottom = Math.Max(y, top + MinimumCropSize);
        }

        left = Math.Max(0, Math.Min(_orientedImage.PixelWidth - MinimumCropSize, left));
        top = Math.Max(0, Math.Min(_orientedImage.PixelHeight - MinimumCropSize, top));
        right = Math.Max(MinimumCropSize, Math.Min(_orientedImage.PixelWidth, right));
        bottom = Math.Max(MinimumCropSize, Math.Min(_orientedImage.PixelHeight, bottom));

        var normalizedLeft = (int)Math.Round(Math.Min(left, right - MinimumCropSize));
        var normalizedTop = (int)Math.Round(Math.Min(top, bottom - MinimumCropSize));
        var width = Math.Max(MinimumCropSize, (int)Math.Round(right - normalizedLeft));
        var height = Math.Max(MinimumCropSize, (int)Math.Round(bottom - normalizedTop));

        return ClampRectToImage(new Int32Rect(normalizedLeft, normalizedTop, width, height));
    }

    private Int32Rect NormalizeAndClampRect(System.Windows.Point start, System.Windows.Point end)
    {
        var x = (int)Math.Round(Math.Min(start.X, end.X));
        var y = (int)Math.Round(Math.Min(start.Y, end.Y));
        var width = Math.Max(MinimumCropSize, (int)Math.Round(Math.Abs(end.X - start.X)));
        var height = Math.Max(MinimumCropSize, (int)Math.Round(Math.Abs(end.Y - start.Y)));
        return ClampRectToImage(new Int32Rect(x, y, width, height));
    }

    private Int32Rect ClampRectToImage(Int32Rect rect)
    {
        var x = Math.Max(0, rect.X);
        var y = Math.Max(0, rect.Y);
        var maxWidth = Math.Max(0, _orientedImage.PixelWidth - x);
        var maxHeight = Math.Max(0, _orientedImage.PixelHeight - y);
        var width = Math.Max(0, Math.Min(maxWidth, rect.Width));
        var height = Math.Max(0, Math.Min(maxHeight, rect.Height));
        return new Int32Rect(x, y, width, height);
    }

    private void UpdateCropModeUI()
    {
        CropModeButton.Tag = _isCropMode ? "active" : "inactive";
        CropModeButton.ToolTip = _isCropMode ? "Crop mode on" : "Toggle crop mode";

        CropControlsPanel.Visibility = _isCropMode ? Visibility.Visible : Visibility.Collapsed;

        ConfirmCropButton.IsEnabled = _isCropMode && (_draftCropSelection.HasValue || _appliedCropSelection.HasValue);
        CancelCropButton.IsEnabled = _isCropMode && _draftCropSelection.HasValue;

        PreviewScrollViewer.Cursor = _isCropMode ? System.Windows.Input.Cursors.Cross : System.Windows.Input.Cursors.Arrow;
        if (_isCropMode)
        {
            CropStatusText.Text = _draftCropSelection.HasValue
                ? "Crop mode: drag to move/resize selection, then confirm."
                : "Crop mode: drag to create selection, then confirm.";
        }
        else
        {
            CropStatusText.Text = _activeToolMode switch
            {
                EditorToolMode.Select => "Select mode: click text to edit, drag to move.",
                EditorToolMode.Pen => "Pen mode: drag to draw.",
                EditorToolMode.Rectangle => "Rectangle mode: drag to draw shape.",
                EditorToolMode.Arrow => "Arrow mode: drag to draw direction.",
                EditorToolMode.Text => "Text mode: click or drag to draw text box.",
                EditorToolMode.Eraser => "Eraser mode: click and drag near annotations to erase.",
                _ => _appliedCropSelection.HasValue
                    ? "Preview is cropped. Enter crop mode to recrop from full image."
                    : "Tip: drag to pan, mouse wheel to zoom."
            };
        }

        StrokeOptionsPanel.Visibility = _activeToolMode is EditorToolMode.Pen or EditorToolMode.Rectangle or EditorToolMode.Arrow
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateTextOptionsPanelVisibility();

        UpdateHistoryButtons();
        UpdateToolButtonStates();

        UpdateCropOverlay();
    }

    private void UpdateCropCursor(CropDragMode mode)
    {
        if (!_isCropMode)
        {
            PreviewScrollViewer.Cursor = System.Windows.Input.Cursors.Arrow;
            return;
        }

        PreviewScrollViewer.Cursor = mode switch
        {
            CropDragMode.Move => System.Windows.Input.Cursors.SizeAll,
            CropDragMode.ResizeN or CropDragMode.ResizeS => System.Windows.Input.Cursors.SizeNS,
            CropDragMode.ResizeE or CropDragMode.ResizeW => System.Windows.Input.Cursors.SizeWE,
            CropDragMode.ResizeNE or CropDragMode.ResizeSW => System.Windows.Input.Cursors.SizeNESW,
            CropDragMode.ResizeNW or CropDragMode.ResizeSE => System.Windows.Input.Cursors.SizeNWSE,
            _ => System.Windows.Input.Cursors.Cross,
        };
    }

    private void ToggleTool(EditorToolMode mode)
    {
        if (_activeToolMode == mode)
        {
            SetActiveTool(EditorToolMode.None);
            return;
        }

        SetActiveTool(mode);
    }

    private void SetActiveTool(EditorToolMode mode)
    {
        if (mode != EditorToolMode.None && _isCropMode)
        {
            CancelCropChangesAndExitCropMode();
        }

        _activeToolMode = mode;
        _isAnnotationDrawing = false;
        _activeStroke = null;
        _activeRectangle = null;
        _activeArrow = null;
        _pendingTextLabelIndex = null;
        _isTextLabelDragging = false;
        _textDragUndoCaptured = false;
        _isEraserDragging = false;
        _hasPendingEraserUndo = false;
        PreviewScrollViewer.ReleaseMouseCapture();
        UpdateCropModeUI();
    }

    private void UpdateToolButtonStates()
    {
        ApplyToolButtonState(SelectToolButton, _activeToolMode == EditorToolMode.Select);
        ApplyToolButtonState(PenToolButton, _activeToolMode == EditorToolMode.Pen);
        ApplyToolButtonState(RectangleToolButton, _activeToolMode == EditorToolMode.Rectangle);
        ApplyToolButtonState(ArrowToolButton, _activeToolMode == EditorToolMode.Arrow);
        ApplyToolButtonState(TextToolButton, _activeToolMode == EditorToolMode.Text);
        ApplyToolButtonState(EraserToolButton, _activeToolMode == EditorToolMode.Eraser);
    }

    private static void ApplyToolButtonState(System.Windows.Controls.Button button, bool isActive)
    {
        button.Tag = isActive ? "active" : "inactive";
        button.Opacity = 1.0;
    }

    private void UpdateTextOptionsPanelVisibility()
    {
        TextOptionsPanel.Visibility = _inlineEditingLabelIndex.HasValue
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void AddTextAnnotation(System.Windows.Point imagePoint, double width, double height)
    {
        PushUndoSnapshot();
        ClearRedoHistory();

        _annotationLabels.Add(new AnnotationLabel
        {
            Position = imagePoint,
            Text = "",
            Width = width,
            Height = height,
            Color = _currentTextColor,
            FontSize = _currentTextSize,
            FontFamilyName = _currentTextFontFamily
        });

        SetActiveTool(EditorToolMode.Select);
        BeginInlineTextEdit(_annotationLabels.Count - 1, selectAll: false);
    }

    private int? FindTextLabelIndexAtPoint(System.Windows.Point imagePoint)
    {
        double hitRadius = _zoom > 0 ? 12 / _zoom : 12;
        int? bestIndex = null;
        var bestDistance = double.MaxValue;

        for (var i = 0; i < _annotationLabels.Count; i++)
        {
            var d = DistanceToLabelBounds(imagePoint, _annotationLabels[i]);
            if (d <= hitRadius && d < bestDistance)
            {
                bestDistance = d;
                bestIndex = i;
            }
        }

        return bestIndex;
    }

    private System.Windows.Point ClampPointToImage(System.Windows.Point point)
    {
        return new System.Windows.Point(
            Math.Max(0, Math.Min(_orientedImage.PixelWidth, point.X)),
            Math.Max(0, Math.Min(_orientedImage.PixelHeight, point.Y)));
    }

    private Rect GetLabelBounds(AnnotationLabel label)
    {
        var text = string.IsNullOrWhiteSpace(label.Text) && !(_inlineEditingLabelIndex.HasValue && ReferenceEquals(_annotationLabels[_inlineEditingLabelIndex.Value], label)) ? "" : label.Text;
        if (string.IsNullOrWhiteSpace(text) && (_inlineEditingLabelIndex.HasValue && ReferenceEquals(_annotationLabels[_inlineEditingLabelIndex.Value], label)))
            text = " ";

        var formattedText = new FormattedText(
            string.IsNullOrEmpty(text) ? " " : text,
            CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface(ResolveFontFamily(label.FontFamilyName), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            label.FontSize,
            System.Windows.Media.Brushes.White,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        if (!double.IsNaN(label.Width) && label.Width > 0)
        {
            formattedText.MaxTextWidth = label.Width;
        }

        var w = double.IsNaN(label.Width) ? formattedText.WidthIncludingTrailingWhitespace : Math.Max(label.Width, formattedText.WidthIncludingTrailingWhitespace);
        var h = double.IsNaN(label.Height) ? formattedText.Height : Math.Max(label.Height, formattedText.Height);
        
        return new Rect(label.Position.X, label.Position.Y, Math.Max(12, w), Math.Max(12, h));
    }

    private static double DistanceToRect(System.Windows.Point point, Rect rect)
    {
        if (rect.Contains(point))
        {
            return 0;
        }

        var dx = Math.Max(rect.Left - point.X, Math.Max(0, point.X - rect.Right));
        var dy = Math.Max(rect.Top - point.Y, Math.Max(0, point.Y - rect.Bottom));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private double DistanceToLabelBounds(System.Windows.Point imagePoint, AnnotationLabel label)
    {
        var bounds = GetLabelBounds(label);
        return DistanceToRect(imagePoint, bounds);
    }

    private System.Windows.Point ImagePointToViewerPoint(System.Windows.Point imagePoint)
    {
        var viewportWidth = PreviewScrollViewer.ViewportWidth > 0
            ? PreviewScrollViewer.ViewportWidth
            : PreviewScrollViewer.ActualWidth;
        var viewportHeight = PreviewScrollViewer.ViewportHeight > 0
            ? PreviewScrollViewer.ViewportHeight
            : PreviewScrollViewer.ActualHeight;

        var horizontalInset = Math.Max(0, (viewportWidth - PreviewImage.Width) / 2.0);
        var verticalInset = Math.Max(0, (viewportHeight - PreviewImage.Height) / 2.0);

        return new System.Windows.Point(
            imagePoint.X * _zoom - PreviewScrollViewer.HorizontalOffset + horizontalInset,
            imagePoint.Y * _zoom - PreviewScrollViewer.VerticalOffset + verticalInset);
    }

    private void BeginInlineTextEdit(int labelIndex, bool selectAll)
    {
        if (labelIndex < 0 || labelIndex >= _annotationLabels.Count)
        {
            return;
        }

        EndInlineTextEdit(commit: true);

        _inlineEditingLabelIndex = labelIndex;
        var label = _annotationLabels[labelIndex];
        _inlineEditorOriginalText = label.Text;

        _inlineTextEditor = new System.Windows.Controls.TextBox
        {
            Text = label.Text,
            MinWidth = 40,
            FontSize = label.FontSize * (_zoom > 0 ? _zoom : 1),
            FontFamily = ResolveFontFamily(label.FontFamilyName),
            Foreground = new SolidColorBrush(label.Color),
            Background = System.Windows.Media.Brushes.Transparent,
            BorderBrush = System.Windows.Media.Brushes.DodgerBlue,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4, 2, 4, 2),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
        };

        if (!double.IsNaN(label.Width) && label.Width > 0)
        {
            _inlineTextEditor.Width = label.Width * _zoom + 12;
        }
        else
        {
            var bounds = GetLabelBounds(label);
            var editorWidth = Math.Max(40, bounds.Width * _zoom + 16);
            _inlineTextEditor.Width = editorWidth;
        }

        if (!double.IsNaN(label.Height) && label.Height > 0)
        {
            _inlineTextEditor.Height = label.Height * _zoom + 6;
        }

        UpdateCropOverlay();
        UpdateTextOptionsPanelVisibility();
        _inlineTextEditor.Focus();
        if (selectAll)
        {
            _inlineTextEditor.SelectAll();
        }
        else
        {
            _inlineTextEditor.CaretIndex = _inlineTextEditor.Text.Length;
        }
    }

    private void InlineTextEditor_OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            EndInlineTextEdit(commit: true);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            EndInlineTextEdit(commit: false);
            e.Handled = true;
        }
    }

    private void InlineTextEditor_OnLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DependencyObject newFocusObj)
        {
            if (IsDescendantOf(newFocusObj, TextOptionsPanel) || IsDescendantOf(newFocusObj, StrokeOptionsPanel))
            {
                return;
            }
        }
        EndInlineTextEdit(commit: true);
    }

    private void EndInlineTextEdit(bool commit)
    {
        if (!_inlineEditingLabelIndex.HasValue || _inlineTextEditor is null)
        {
            return;
        }

        var labelIndex = _inlineEditingLabelIndex.Value;
        if (labelIndex >= 0 && labelIndex < _annotationLabels.Count)
        {
            if (commit)
            {
                var newText = _inlineTextEditor.Text.Trim();
                var label = _annotationLabels[labelIndex];

                var formattedText = new FormattedText(
                    string.IsNullOrEmpty(newText) ? " " : newText,
                    CultureInfo.CurrentUICulture,
                    System.Windows.FlowDirection.LeftToRight,
                    new Typeface(ResolveFontFamily(label.FontFamilyName), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                    label.FontSize,
                    System.Windows.Media.Brushes.White,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);

                if (!double.IsNaN(label.Width) && label.Width > 0)
                {
                    formattedText.MaxTextWidth = label.Width;
                }

                var textWidth = Math.Max(12, formattedText.WidthIncludingTrailingWhitespace + 2);
                var textHeight = Math.Max(12, formattedText.Height);

                bool textChanged = !string.Equals(newText, _inlineEditorOriginalText, StringComparison.Ordinal);
                bool boundsChanged = double.IsNaN(label.Width) || Math.Abs(label.Width - textWidth) > 0.1 || double.IsNaN(label.Height) || Math.Abs(label.Height - textHeight) > 0.1;

                if (textChanged || boundsChanged)
                {
                    PushUndoSnapshot();
                    ClearRedoHistory();

                    if (string.IsNullOrWhiteSpace(newText))
                    {
                        _annotationLabels.RemoveAt(labelIndex);
                    }
                    else
                    {
                        label.Text = newText;
                        label.Width = textWidth;
                        label.Height = textHeight;
                    }
                }
            }
            else
            {
                _annotationLabels[labelIndex].Text = _inlineEditorOriginalText;
            }
        }

        _inlineTextEditor.PreviewKeyDown -= InlineTextEditor_OnPreviewKeyDown;
        _inlineTextEditor.LostKeyboardFocus -= InlineTextEditor_OnLostKeyboardFocus;
        _inlineTextEditor = null;
        _inlineEditingLabelIndex = null;
        _inlineEditorOriginalText = string.Empty;
        UpdateTextOptionsPanelVisibility();
        UpdateCropOverlay();
        
        Keyboard.ClearFocus();
        this.Focus();
    }

    private bool EraseNearestAnnotation(System.Windows.Point imagePoint, bool captureUndo)
    {
        double eraseRadius = _zoom > 0 ? 26 / _zoom : 26;
        var closestDistance = double.MaxValue;
        Action? eraseAction = null;

        for (var i = 0; i < _annotationLabels.Count; i++)
        {
            var index = i;
            var d = DistanceToLabelBounds(imagePoint, _annotationLabels[index]);
            if (d < closestDistance)
            {
                closestDistance = d;
                eraseAction = () => _annotationLabels.RemoveAt(index);
            }
        }

        for (var i = 0; i < _annotationRectangles.Count; i++)
        {
            var index = i;
            var rect = _annotationRectangles[index].Rect;
            var d = DistanceToRect(imagePoint, new Rect(rect.X, rect.Y, rect.Width, rect.Height));
            if (d < closestDistance)
            {
                closestDistance = d;
                eraseAction = () => _annotationRectangles.RemoveAt(index);
            }
        }

        for (var i = 0; i < _annotationArrows.Count; i++)
        {
            var index = i;
            var arrow = _annotationArrows[index];
            var d = DistancePointToSegment(imagePoint, arrow.Start, arrow.End);
            if (d < closestDistance)
            {
                closestDistance = d;
                eraseAction = () => _annotationArrows.RemoveAt(index);
            }
        }

        for (var i = 0; i < _annotationStrokes.Count; i++)
        {
            var index = i;
            var d = DistanceToStroke(imagePoint, _annotationStrokes[index]);
            if (d < closestDistance)
            {
                closestDistance = d;
                eraseAction = () => _annotationStrokes.RemoveAt(index);
            }
        }

        if (closestDistance <= eraseRadius)
        {
            if (captureUndo)
            {
                PushUndoSnapshot();
                ClearRedoHistory();
            }
            eraseAction?.Invoke();
            return true;
        }

        return false;
    }

    private static double DistanceToStroke(System.Windows.Point point, AnnotationStroke stroke)
    {
        if (stroke.Points.Count == 0)
        {
            return double.MaxValue;
        }

        if (stroke.Points.Count == 1)
        {
            return Distance(point, stroke.Points[0]);
        }

        var minDistance = double.MaxValue;
        for (var i = 1; i < stroke.Points.Count; i++)
        {
            var d = DistancePointToSegment(point, stroke.Points[i - 1], stroke.Points[i]);
            if (d < minDistance)
            {
                minDistance = d;
            }
        }

        return minDistance;
    }

    private static double Distance(System.Windows.Point a, System.Windows.Point b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static double DistancePointToSegment(System.Windows.Point p, System.Windows.Point a, System.Windows.Point b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        if (Math.Abs(dx) < 0.0001 && Math.Abs(dy) < 0.0001)
        {
            return Distance(p, a);
        }

        var t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / (dx * dx + dy * dy);
        t = Math.Max(0, Math.Min(1, t));
        var projection = new System.Windows.Point(a.X + t * dx, a.Y + t * dy);
        return Distance(p, projection);
    }

    private void ClearAnnotations()
    {
        if (_annotationStrokes.Count == 0 && _annotationRectangles.Count == 0 && _annotationArrows.Count == 0 && _annotationLabels.Count == 0)
        {
            return;
        }

        PushUndoSnapshot();
        ClearRedoHistory();
        _annotationStrokes.Clear();
        _annotationRectangles.Clear();
        _annotationArrows.Clear();
        _annotationLabels.Clear();
        EndInlineTextEdit(commit: false);
        _activeStroke = null;
        _activeRectangle = null;
        _activeArrow = null;
    }

    private void StrokeColorOption_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.RadioButton radio || radio.Tag is not string colorName)
        {
            return;
        }

        _currentStrokeColor = colorName switch
        {
            "Aqua" => System.Windows.Media.Colors.Aqua,
            "Yellow" => System.Windows.Media.Colors.Yellow,
            "Red" => System.Windows.Media.Colors.Red,
            "Black" => System.Windows.Media.Colors.Black,
            _ => System.Windows.Media.Colors.White
        };

        UpdateStrokeOptionSelectionUi();
    }

    private void StrokeSizeOption_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.RadioButton radio &&
            radio.Tag is string sizeValue &&
            double.TryParse(sizeValue, NumberStyles.Number, CultureInfo.InvariantCulture, out var size))
        {
            _currentStrokeThickness = Math.Max(1, Math.Min(12, size));
            UpdateStrokeOptionSelectionUi();
        }
    }

    private void ApplyLiveStyleToEditor()
    {
        if (_inlineEditingLabelIndex.HasValue && _inlineTextEditor != null)
        {
            var editingLabel = _annotationLabels[_inlineEditingLabelIndex.Value];
            editingLabel.Color = _currentTextColor;
            editingLabel.FontSize = _currentTextSize;
            editingLabel.FontFamilyName = _currentTextFontFamily;

            _inlineTextEditor.FontSize = _currentTextSize * (_zoom > 0 ? _zoom : 1);
            _inlineTextEditor.FontFamily = ResolveFontFamily(_currentTextFontFamily);
            _inlineTextEditor.Foreground = new SolidColorBrush(_currentTextColor);
        }
    }

    private void TextColorOption_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.RadioButton radio || radio.Tag is not string colorName)
        {
            return;
        }

        _currentTextColor = colorName switch
        {
            "Aqua" => System.Windows.Media.Colors.Aqua,
            "Yellow" => System.Windows.Media.Colors.Yellow,
            "Red" => System.Windows.Media.Colors.Red,
            "Black" => System.Windows.Media.Colors.Black,
            _ => System.Windows.Media.Colors.White
        };

        ApplyLiveStyleToEditor();
        UpdateTextOptionSelectionUi();
    }

    private void TextSizeTextBox_OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = !Regex.IsMatch(e.Text, "^[0-9.]$");
    }

    private void TextSizeTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isUpdatingTextSizeText)
        {
            return;
        }

        var raw = TextSizeTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var size))
        {
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out size))
            {
                return;
            }
        }

        _currentTextSize = Math.Max(6, Math.Min(300, size));
        ApplyLiveStyleToEditor();
    }

    private void TextSizeTextBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        UpdateTextOptionSelectionUi();
    }

    private void TextSizeTextBox_OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            UpdateTextOptionSelectionUi();
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void TextFontFamilyComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TextFontFamilyComboBox.SelectedItem is FontOption option)
        {
            _currentTextFontFamily = option.Name;
            ApplyLiveStyleToEditor();
            
            if (TextFontFamilyComboBox.Text != option.Name)
            {
                _suppressFontSearchUpdate = true;
                TextFontFamilyComboBox.Text = option.Name;
                _suppressFontSearchUpdate = false;
            }
            return;
        }

        var typedValue = TextFontFamilyComboBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(typedValue))
        {
            return;
        }

        var bestMatch = _fontOptions.FirstOrDefault(opt =>
            string.Equals(opt.Name, typedValue, StringComparison.OrdinalIgnoreCase));
        if (bestMatch != null)
        {
            _currentTextFontFamily = bestMatch.Name;
            ApplyLiveStyleToEditor();
            
            if (TextFontFamilyComboBox.SelectedItem != bestMatch)
            {
                _suppressFontSearchUpdate = true;
                TextFontFamilyComboBox.SelectedItem = bestMatch;
                TextFontFamilyComboBox.Text = bestMatch.Name;
                _suppressFontSearchUpdate = false;
            }
        }
    }

    private void ImagePreviewWindow_OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)
        {
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.Z)
        {
            UndoAnnotations();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.Y)
        {
            RedoAnnotations();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) && e.Key == Key.S)
        {
            SaveButton_OnClick(sender, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && _isCropMode)
        {
            ConfirmCropButton_OnClick(sender, new RoutedEventArgs());
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (_isCropMode)
            {
                CancelCropButton_OnClick(sender, new RoutedEventArgs());
                e.Handled = true;
                return;
            }

            if (_activeToolMode != EditorToolMode.None)
            {
                SetActiveTool(EditorToolMode.None);
                e.Handled = true;
                return;
            }
        }

        switch (e.Key)
        {
            case Key.P:
                ToggleTool(EditorToolMode.Pen);
                e.Handled = true;
                break;
            case Key.E:
                ToggleTool(EditorToolMode.Eraser);
                e.Handled = true;
                break;
            case Key.C:
                CropModeButton_OnClick(sender, new RoutedEventArgs());
                e.Handled = true;
                break;
            case Key.R:
                ToggleTool(EditorToolMode.Rectangle);
                e.Handled = true;
                break;
            case Key.A:
                ToggleTool(EditorToolMode.Arrow);
                e.Handled = true;
                break;
            case Key.T:
                ToggleTool(EditorToolMode.Text);
                e.Handled = true;
                break;
            case Key.S:
                ToggleTool(EditorToolMode.Select);
                e.Handled = true;
                break;
            case Key.F:
                FitButton_OnClick(sender, new RoutedEventArgs());
                e.Handled = true;
                break;
        }
    }

    private System.Windows.Input.Cursor GetCursorForTool(EditorToolMode toolMode)
    {
        return toolMode switch
        {
            EditorToolMode.Eraser => System.Windows.Input.Cursors.Hand,
            EditorToolMode.Text => System.Windows.Input.Cursors.IBeam,
            EditorToolMode.Pen or EditorToolMode.Rectangle or EditorToolMode.Arrow => System.Windows.Input.Cursors.Cross,
            EditorToolMode.Select => System.Windows.Input.Cursors.Arrow,
            _ => System.Windows.Input.Cursors.Arrow,
        };
    }

    private void PushUndoSnapshot()
    {
        _undoStack.Push(CaptureAnnotationSnapshot());
        UpdateHistoryButtons();
    }

    private void ClearRedoHistory()
    {
        _redoStack.Clear();
        UpdateHistoryButtons();
    }

    private void UpdateHistoryButtons()
    {
        UndoButton.IsEnabled = _undoStack.Count > 0;
        RedoButton.IsEnabled = _redoStack.Count > 0;
    }

    private void UpdateStrokeOptionSelectionUi()
    {
        var colorKey = _currentStrokeColor == System.Windows.Media.Colors.Aqua ? "Aqua"
            : _currentStrokeColor == System.Windows.Media.Colors.Yellow ? "Yellow"
            : _currentStrokeColor == System.Windows.Media.Colors.Red ? "Red"
            : _currentStrokeColor == System.Windows.Media.Colors.Black ? "Black"
            : "White";

        ColorWhiteButton.IsChecked = colorKey == "White";
        ColorAquaButton.IsChecked = colorKey == "Aqua";
        ColorYellowButton.IsChecked = colorKey == "Yellow";
        ColorRedButton.IsChecked = colorKey == "Red";
        ColorBlackButton.IsChecked = colorKey == "Black";

        var size = (int)Math.Round(_currentStrokeThickness);
        Size1Button.IsChecked = size == 1;
        Size2Button.IsChecked = size == 2;
        Size3Button.IsChecked = size == 3;
        Size4Button.IsChecked = size == 4;
        Size6Button.IsChecked = size == 6;
        Size8Button.IsChecked = size == 8;
    }

    private void UpdateTextOptionSelectionUi()
    {
        var colorKey = _currentTextColor == System.Windows.Media.Colors.Aqua ? "Aqua"
            : _currentTextColor == System.Windows.Media.Colors.Yellow ? "Yellow"
            : _currentTextColor == System.Windows.Media.Colors.Red ? "Red"
            : _currentTextColor == System.Windows.Media.Colors.Black ? "Black"
            : "White";

        TextColorWhiteButton.IsChecked = colorKey == "White";
        TextColorAquaButton.IsChecked = colorKey == "Aqua";
        TextColorYellowButton.IsChecked = colorKey == "Yellow";
        TextColorRedButton.IsChecked = colorKey == "Red";
        TextColorBlackButton.IsChecked = colorKey == "Black";

        _isUpdatingTextSizeText = true;
        TextSizeTextBox.Text = _currentTextSize.ToString("0.##", CultureInfo.InvariantCulture);
        _isUpdatingTextSizeText = false;

        SelectCurrentFontInCombo(clearFilter: false);
    }

    private static System.Windows.Media.FontFamily ResolveFontFamily(string fontFamilyName)
    {
        if (string.IsNullOrWhiteSpace(fontFamilyName))
        {
            return new System.Windows.Media.FontFamily("Bahnschrift");
        }

        try
        {
            return new System.Windows.Media.FontFamily(fontFamilyName);
        }
        catch
        {
            return new System.Windows.Media.FontFamily("Bahnschrift");
        }
    }

    private AnnotationSnapshot CaptureAnnotationSnapshot()
    {
        var strokes = new List<AnnotationStroke>(_annotationStrokes.Count);
        foreach (var stroke in _annotationStrokes)
        {
            strokes.Add(CloneStroke(stroke));
        }

        var rectangles = new List<AnnotationRectangle>(_annotationRectangles.Count);
        foreach (var rectangle in _annotationRectangles)
        {
            rectangles.Add(CloneRectangle(rectangle));
        }

        var arrows = new List<AnnotationArrow>(_annotationArrows.Count);
        foreach (var arrow in _annotationArrows)
        {
            arrows.Add(CloneArrow(arrow));
        }

        var labels = new List<AnnotationLabel>(_annotationLabels.Count);
        foreach (var label in _annotationLabels)
        {
            labels.Add(CloneLabel(label));
        }

        return new AnnotationSnapshot
        {
            Strokes = strokes,
            Rectangles = rectangles,
            Arrows = arrows,
            Labels = labels
        };
    }

    private void ApplyAnnotationSnapshot(AnnotationSnapshot snapshot)
    {
        _annotationStrokes.Clear();
        foreach (var stroke in snapshot.Strokes)
        {
            _annotationStrokes.Add(CloneStroke(stroke));
        }

        _annotationRectangles.Clear();
        foreach (var rectangle in snapshot.Rectangles)
        {
            _annotationRectangles.Add(CloneRectangle(rectangle));
        }

        _annotationArrows.Clear();
        foreach (var arrow in snapshot.Arrows)
        {
            _annotationArrows.Add(CloneArrow(arrow));
        }

        _annotationLabels.Clear();
        foreach (var label in snapshot.Labels)
        {
            _annotationLabels.Add(CloneLabel(label));
        }

        _activeStroke = null;
        _activeRectangle = null;
        _activeArrow = null;
        _isAnnotationDrawing = false;
        _pendingTextLabelIndex = null;
        _isTextLabelDragging = false;
        _textDragUndoCaptured = false;
        _isEraserDragging = false;
        _hasPendingEraserUndo = false;
        EndInlineTextEdit(commit: false);
    }

    private static AnnotationStroke CloneStroke(AnnotationStroke stroke)
    {
        return new AnnotationStroke
        {
            Points = new List<System.Windows.Point>(stroke.Points),
            Color = stroke.Color,
            Thickness = stroke.Thickness
        };
    }

    private static AnnotationRectangle CloneRectangle(AnnotationRectangle rectangle)
    {
        return new AnnotationRectangle
        {
            Rect = rectangle.Rect,
            Color = rectangle.Color,
            Thickness = rectangle.Thickness
        };
    }

    private static AnnotationArrow CloneArrow(AnnotationArrow arrow)
    {
        return new AnnotationArrow
        {
            Start = arrow.Start,
            End = arrow.End,
            Color = arrow.Color,
            Thickness = arrow.Thickness
        };
    }

    private static AnnotationLabel CloneLabel(AnnotationLabel label)
    {
        return new AnnotationLabel
        {
            Text = label.Text,
            Position = label.Position,
            Width = label.Width,
            Height = label.Height,
            Color = label.Color,
            FontSize = label.FontSize,
            FontFamilyName = label.FontFamilyName
        };
    }

    private void UndoAnnotations()
    {
        if (_undoStack.Count == 0)
        {
            return;
        }

        _redoStack.Push(CaptureAnnotationSnapshot());
        var snapshot = _undoStack.Pop();
        ApplyAnnotationSnapshot(snapshot);
        UpdateHistoryButtons();
        CropStatusText.Text = "Undid annotation change.";
        UpdateCropModeUI();
    }

    private void RedoAnnotations()
    {
        if (_redoStack.Count == 0)
        {
            return;
        }

        _undoStack.Push(CaptureAnnotationSnapshot());
        var snapshot = _redoStack.Pop();
        ApplyAnnotationSnapshot(snapshot);
        UpdateHistoryButtons();
        CropStatusText.Text = "Redid annotation change.";
        UpdateCropModeUI();
    }

    private void UndoButton_OnClick(object sender, RoutedEventArgs e)
    {
        UndoAnnotations();
    }

    private void RedoButton_OnClick(object sender, RoutedEventArgs e)
    {
        RedoAnnotations();
    }

    private void UpdateCropOverlay()
    {
        if (CropOverlayCanvas == null || _isThumbResizing)
        {
            return;
        }

        CropOverlayCanvas.Children.Clear();
        ConfirmCropButton.IsEnabled = _isCropMode && (_draftCropSelection.HasValue || _appliedCropSelection.HasValue);
        CancelCropButton.IsEnabled = _isCropMode && _draftCropSelection.HasValue;

        DrawAnnotationOverlayElements();

        if (!_isCropMode)
        {
            return;
        }

        if (!_draftCropSelection.HasValue)
        {
            CropStatusText.Text = _isCropMode
                ? "Crop mode: drag to create selection."
                : "Tip: drag to pan, mouse wheel to zoom.";
            return;
        }

        var selection = ClampRectToImage(_draftCropSelection.Value);
        if (selection.Width <= 0 || selection.Height <= 0)
        {
            _draftCropSelection = null;
            CropStatusText.Text = _isCropMode
                ? "Crop mode: drag to create selection."
                : "Tip: drag to pan, mouse wheel to zoom.";
            return;
        }

        _draftCropSelection = selection;
        CropStatusText.Text = $"Crop: {selection.Width}x{selection.Height}px";

        var x = selection.X * _zoom;
        var y = selection.Y * _zoom;
        var width = selection.Width * _zoom;
        var height = selection.Height * _zoom;

        var canvasWidth = Math.Max(0, CropOverlayCanvas.Width);
        var canvasHeight = Math.Max(0, CropOverlayCanvas.Height);
        var maskBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(90, 0, 0, 0));

        AddOverlayRect(0, 0, canvasWidth, y, maskBrush);
        AddOverlayRect(0, y + height, canvasWidth, Math.Max(0, canvasHeight - (y + height)), maskBrush);
        AddOverlayRect(0, y, x, height, maskBrush);
        AddOverlayRect(x + width, y, Math.Max(0, canvasWidth - (x + width)), height, maskBrush);

        var border = new System.Windows.Shapes.Rectangle
        {
            Width = width,
            Height = height,
            Stroke = System.Windows.Media.Brushes.White,
            StrokeThickness = 1.5,
            Fill = System.Windows.Media.Brushes.Transparent,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(border, x);
        Canvas.SetTop(border, y);
        CropOverlayCanvas.Children.Add(border);

        AddHandle(x, y);
        AddHandle(x + width / 2.0, y);
        AddHandle(x + width, y);
        AddHandle(x, y + height / 2.0);
        AddHandle(x + width, y + height / 2.0);
        AddHandle(x, y + height);
        AddHandle(x + width / 2.0, y + height);
        AddHandle(x + width, y + height);
    }

    private void DrawAnnotationOverlayElements()
    {
        foreach (var stroke in _annotationStrokes)
        {
            if (stroke.Points.Count < 2)
            {
                continue;
            }

            var strokeBrush = new SolidColorBrush(stroke.Color);
            strokeBrush.Freeze();

            var polyline = new System.Windows.Shapes.Polyline
            {
                Stroke = strokeBrush,
                StrokeThickness = stroke.Thickness,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };

            foreach (var point in stroke.Points)
            {
                polyline.Points.Add(new System.Windows.Point(point.X * _zoom, point.Y * _zoom));
            }

            CropOverlayCanvas.Children.Add(polyline);
        }

        foreach (var rectangle in _annotationRectangles)
        {
            var rect = rectangle.Rect;
            var strokeBrush = new SolidColorBrush(rectangle.Color);
            strokeBrush.Freeze();
            var shape = new System.Windows.Shapes.Rectangle
            {
                Width = rect.Width * _zoom,
                Height = rect.Height * _zoom,
                Stroke = strokeBrush,
                StrokeThickness = rectangle.Thickness,
                Fill = System.Windows.Media.Brushes.Transparent,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(shape, rect.X * _zoom);
            Canvas.SetTop(shape, rect.Y * _zoom);
            CropOverlayCanvas.Children.Add(shape);
        }

        foreach (var arrow in _annotationArrows)
        {
            var arrowBrush = new SolidColorBrush(arrow.Color);
            arrowBrush.Freeze();
            var arrowPen = new System.Windows.Media.Pen(arrowBrush, arrow.Thickness);
            AddArrowToCanvas(arrow.Start, arrow.End, arrowPen);
        }

        foreach (var label in _annotationLabels)
        {
            if (_inlineEditingLabelIndex.HasValue && _inlineEditingLabelIndex.Value >= 0 && _inlineEditingLabelIndex.Value < _annotationLabels.Count &&
                ReferenceEquals(label, _annotationLabels[_inlineEditingLabelIndex.Value]))
            {
                continue;
            }

            var labelBrush = new SolidColorBrush(label.Color);
            labelBrush.Freeze();
            var text = new TextBlock
            {
                Text = string.IsNullOrEmpty(label.Text) ? " " : label.Text,
                Foreground = labelBrush,
                FontWeight = FontWeights.SemiBold,
                FontSize = label.FontSize * _zoom,
                FontFamily = ResolveFontFamily(label.FontFamilyName),
                IsHitTestVisible = false
            };
            if (!double.IsNaN(label.Width))
            {
                text.Width = label.Width * _zoom;
                text.TextWrapping = TextWrapping.Wrap;
            }
            if (!double.IsNaN(label.Height))
            {
                text.Height = label.Height * _zoom;
            }
            Canvas.SetLeft(text, label.Position.X * _zoom);
            Canvas.SetTop(text, label.Position.Y * _zoom);
            CropOverlayCanvas.Children.Add(text);
        }

        if (_inlineEditingLabelIndex.HasValue && _inlineTextEditor is not null && _inlineEditingLabelIndex.Value >= 0 && _inlineEditingLabelIndex.Value < _annotationLabels.Count)
        {
            var editingLabel = _annotationLabels[_inlineEditingLabelIndex.Value];
            _inlineTextEditor.FontSize = editingLabel.FontSize * (_zoom > 0 ? _zoom : 1);
            if (!double.IsNaN(editingLabel.Width) && editingLabel.Width > 0)
            {
                _inlineTextEditor.Width = editingLabel.Width * _zoom + 12;
            }
            if (!double.IsNaN(editingLabel.Height) && editingLabel.Height > 0)
            {
                _inlineTextEditor.Height = editingLabel.Height * _zoom + 6;
            }

            if (_inlineTextEditor.Parent is System.Windows.Controls.Panel parentPanel)
            {
                parentPanel.Children.Remove(_inlineTextEditor);
            }

            var editWrapper = new System.Windows.Controls.Grid();
            editWrapper.Children.Add(_inlineTextEditor);

            double startWidth = 0;
            double startHeight = 0;
            System.Windows.Point startMousePos = default;

            var rightThumb = new System.Windows.Controls.Primitives.Thumb { Width = 8, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Cursor = System.Windows.Input.Cursors.SizeWE, Opacity = 0 };
            rightThumb.DragStarted += (s, e) =>
            {
                startWidth = double.IsNaN(_inlineTextEditor.Width) ? _inlineTextEditor.ActualWidth : _inlineTextEditor.Width;
                startMousePos = System.Windows.Input.Mouse.GetPosition(CropOverlayCanvas);
                _isThumbResizing = true;
                e.Handled = true;
            };
            rightThumb.DragDelta += (s, e) =>
            {
                var curPos = System.Windows.Input.Mouse.GetPosition(CropOverlayCanvas);
                var newWidth = Math.Max(40, startWidth + (curPos.X - startMousePos.X));
                _inlineTextEditor.Width = newWidth;
                editingLabel.Width = Math.Max(12, (newWidth - 12) / (_zoom > 0 ? _zoom : 1));
                e.Handled = true;
            };
            rightThumb.DragCompleted += (s, e) =>
            {
                _isThumbResizing = false;
                UpdateCropOverlay();
                e.Handled = true;
            };
            editWrapper.Children.Add(rightThumb);

            var bottomThumb = new System.Windows.Controls.Primitives.Thumb { Height = 8, VerticalAlignment = System.Windows.VerticalAlignment.Bottom, Cursor = System.Windows.Input.Cursors.SizeNS, Opacity = 0 };
            bottomThumb.DragStarted += (s, e) =>
            {
                startHeight = double.IsNaN(_inlineTextEditor.Height) ? _inlineTextEditor.ActualHeight : _inlineTextEditor.Height;
                startMousePos = System.Windows.Input.Mouse.GetPosition(CropOverlayCanvas);
                _isThumbResizing = true;
                e.Handled = true;
            };
            bottomThumb.DragDelta += (s, e) =>
            {
                var curPos = System.Windows.Input.Mouse.GetPosition(CropOverlayCanvas);
                var newHeight = Math.Max(20, startHeight + (curPos.Y - startMousePos.Y));
                _inlineTextEditor.Height = newHeight;
                editingLabel.Height = Math.Max(12, (newHeight - 6) / (_zoom > 0 ? _zoom : 1));
                e.Handled = true;
            };
            bottomThumb.DragCompleted += (s, e) =>
            {
                _isThumbResizing = false;
                UpdateCropOverlay();
                e.Handled = true;
            };
            editWrapper.Children.Add(bottomThumb);

            var bottomRightThumb = new System.Windows.Controls.Primitives.Thumb { Width = 12, Height = 12, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, VerticalAlignment = System.Windows.VerticalAlignment.Bottom, Cursor = System.Windows.Input.Cursors.SizeNWSE, Opacity = 0 };
            bottomRightThumb.DragStarted += (s, e) =>
            {
                startWidth = double.IsNaN(_inlineTextEditor.Width) ? _inlineTextEditor.ActualWidth : _inlineTextEditor.Width;
                startHeight = double.IsNaN(_inlineTextEditor.Height) ? _inlineTextEditor.ActualHeight : _inlineTextEditor.Height;
                startMousePos = System.Windows.Input.Mouse.GetPosition(CropOverlayCanvas);
                _isThumbResizing = true;
                e.Handled = true;
            };
            bottomRightThumb.DragDelta += (s, e) =>
            {
                var curPos = System.Windows.Input.Mouse.GetPosition(CropOverlayCanvas);
                var newWidth = Math.Max(40, startWidth + (curPos.X - startMousePos.X));
                var newHeight = Math.Max(20, startHeight + (curPos.Y - startMousePos.Y));
                _inlineTextEditor.Width = newWidth;
                _inlineTextEditor.Height = newHeight;
                editingLabel.Width = Math.Max(12, (newWidth - 12) / (_zoom > 0 ? _zoom : 1));
                editingLabel.Height = Math.Max(12, (newHeight - 6) / (_zoom > 0 ? _zoom : 1));
                e.Handled = true;
            };
            bottomRightThumb.DragCompleted += (s, e) =>
            {
                _isThumbResizing = false;
                UpdateCropOverlay();
                e.Handled = true;
            };
            editWrapper.Children.Add(bottomRightThumb);

            Canvas.SetLeft(editWrapper, editingLabel.Position.X * _zoom - 5);
            Canvas.SetTop(editWrapper, editingLabel.Position.Y * _zoom - 3);
            CropOverlayCanvas.Children.Add(editWrapper);
        }

        if (_activeStroke is { Count: > 1 })
        {
            var previewBrush = new SolidColorBrush(_currentStrokeColor);
            previewBrush.Freeze();
            var activeLine = new System.Windows.Shapes.Polyline
            {
                Stroke = previewBrush,
                StrokeThickness = _currentStrokeThickness,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            };

            foreach (var point in _activeStroke)
            {
                activeLine.Points.Add(new System.Windows.Point(point.X * _zoom, point.Y * _zoom));
            }

            CropOverlayCanvas.Children.Add(activeLine);
        }

        if (_activeRectangle.HasValue)
        {
            var rect = _activeRectangle.Value;
            var previewBrush = new SolidColorBrush(_currentStrokeColor);
            previewBrush.Freeze();
            var activeRect = new System.Windows.Shapes.Rectangle
            {
                Width = rect.Width * _zoom,
                Height = rect.Height * _zoom,
                Stroke = previewBrush,
                StrokeThickness = _currentStrokeThickness,
                Fill = System.Windows.Media.Brushes.Transparent,
                StrokeDashArray = new DoubleCollection { 4, 2 },
                IsHitTestVisible = false
            };
            Canvas.SetLeft(activeRect, rect.X * _zoom);
            Canvas.SetTop(activeRect, rect.Y * _zoom);
            CropOverlayCanvas.Children.Add(activeRect);
        }

        if (_activeArrow.HasValue)
        {
            var previewBrush = new SolidColorBrush(_currentStrokeColor);
            previewBrush.Freeze();
            var previewPen = new System.Windows.Media.Pen(previewBrush, _currentStrokeThickness);
            AddArrowToCanvas(_activeArrow.Value.Start, _activeArrow.Value.End, previewPen);
        }
    }

    private void AddArrowToCanvas(System.Windows.Point start, System.Windows.Point end, System.Windows.Media.Pen pen)
    {
        var scaledStart = new System.Windows.Point(start.X * _zoom, start.Y * _zoom);
        var scaledEnd = new System.Windows.Point(end.X * _zoom, end.Y * _zoom);

        var line = new System.Windows.Shapes.Line
        {
            X1 = scaledStart.X,
            Y1 = scaledStart.Y,
            X2 = scaledEnd.X,
            Y2 = scaledEnd.Y,
            Stroke = pen.Brush,
            StrokeThickness = pen.Thickness,
            IsHitTestVisible = false
        };
        CropOverlayCanvas.Children.Add(line);

        var dx = scaledEnd.X - scaledStart.X;
        var dy = scaledEnd.Y - scaledStart.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 0.001)
        {
            return;
        }

        var ux = dx / len;
        var uy = dy / len;
        var size = 10.0;

        var p1 = new System.Windows.Point(
            scaledEnd.X - ux * size - uy * size * 0.45,
            scaledEnd.Y - uy * size + ux * size * 0.45);
        var p2 = new System.Windows.Point(
            scaledEnd.X - ux * size + uy * size * 0.45,
            scaledEnd.Y - uy * size - ux * size * 0.45);

        var head = new System.Windows.Shapes.Polygon
        {
            Points = new PointCollection { scaledEnd, p1, p2 },
            Fill = pen.Brush,
            Stroke = pen.Brush,
            StrokeThickness = pen.Thickness,
            IsHitTestVisible = false
        };
        CropOverlayCanvas.Children.Add(head);
    }

    private void DrawAnnotationsToDrawingContext(DrawingContext dc, double scale)
    {
        foreach (var stroke in _annotationStrokes)
        {
            if (stroke.Points.Count < 2)
            {
                continue;
            }

            var strokeBrush = new SolidColorBrush(stroke.Color);
            strokeBrush.Freeze();
            var strokePen = new System.Windows.Media.Pen(strokeBrush, stroke.Thickness);
            strokePen.LineJoin = PenLineJoin.Round;
            strokePen.StartLineCap = PenLineCap.Round;
            strokePen.EndLineCap = PenLineCap.Round;
            strokePen.Freeze();

            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(stroke.Points[0], false, false);
                g.PolyLineTo(stroke.Points.GetRange(1, stroke.Points.Count - 1), true, true);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, strokePen, geometry);
        }

        foreach (var rectangle in _annotationRectangles)
        {
            var rectBrush = new SolidColorBrush(rectangle.Color);
            rectBrush.Freeze();
            var rectPen = new System.Windows.Media.Pen(rectBrush, rectangle.Thickness);
            dc.DrawRectangle(null, rectPen, new Rect(rectangle.Rect.X, rectangle.Rect.Y, rectangle.Rect.Width, rectangle.Rect.Height));
        }

        foreach (var arrow in _annotationArrows)
        {
            var arrowBrush = new SolidColorBrush(arrow.Color);
            arrowBrush.Freeze();
            var arrowPen = new System.Windows.Media.Pen(arrowBrush, arrow.Thickness);
            dc.DrawLine(arrowPen, arrow.Start, arrow.End);

            var dx = arrow.End.X - arrow.Start.X;
            var dy = arrow.End.Y - arrow.Start.Y;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 0.001)
            {
                continue;
            }

            var ux = dx / len;
            var uy = dy / len;
            var size = 9.0;
            var p1 = new System.Windows.Point(arrow.End.X - ux * size - uy * size * 0.45, arrow.End.Y - uy * size + ux * size * 0.45);
            var p2 = new System.Windows.Point(arrow.End.X - ux * size + uy * size * 0.45, arrow.End.Y - uy * size - ux * size * 0.45);

            var head = new StreamGeometry();
            using (var g = head.Open())
            {
                g.BeginFigure(arrow.End, true, true);
                g.LineTo(p1, true, false);
                g.LineTo(p2, true, false);
            }
            head.Freeze();
            dc.DrawGeometry(arrowBrush, arrowPen, head);
        }

        foreach (var label in _annotationLabels)
        {
            var textBrush = new SolidColorBrush(label.Color);
            textBrush.Freeze();
            var text = new FormattedText(
                string.IsNullOrEmpty(label.Text) ? " " : label.Text,
                System.Globalization.CultureInfo.CurrentUICulture,
                System.Windows.FlowDirection.LeftToRight,
                new Typeface(ResolveFontFamily(label.FontFamilyName), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                label.FontSize,
                textBrush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);

            if (!double.IsNaN(label.Width) && label.Width > 0)
            {
                text.MaxTextWidth = label.Width;
            }

            dc.DrawText(text, label.Position);
        }
    }

    private void AddOverlayRect(double x, double y, double width, double height, System.Windows.Media.Brush fill)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var rect = new System.Windows.Shapes.Rectangle
        {
            Width = width,
            Height = height,
            Fill = fill,
            IsHitTestVisible = false
        };

        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        CropOverlayCanvas.Children.Add(rect);
    }

    private void AddHandle(double centerX, double centerY)
    {
        var handle = new System.Windows.Shapes.Rectangle
        {
            Width = HandleSize,
            Height = HandleSize,
            Fill = System.Windows.Media.Brushes.White,
            Stroke = System.Windows.Media.Brushes.Black,
            StrokeThickness = 1,
            RadiusX = 2,
            RadiusY = 2,
            IsHitTestVisible = false
        };

        Canvas.SetLeft(handle, centerX - HandleSize / 2.0);
        Canvas.SetTop(handle, centerY - HandleSize / 2.0);
        CropOverlayCanvas.Children.Add(handle);
    }

    private static string ResolveSaveFolderPath(string? folderPath)
    {
        return string.IsNullOrWhiteSpace(folderPath)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Clipcat")
            : folderPath;
    }
}
