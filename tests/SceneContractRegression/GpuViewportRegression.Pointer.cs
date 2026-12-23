using System.Numerics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using GammaSandbox.Models;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;
using Vector = Avalonia.Vector;

namespace SceneContractRegression;

internal static partial class GpuViewportRegression
{
    internal static void CheckViewportInput()
    {
        Environment.SetEnvironmentVariable("GS_3D_BACKEND", "software");
        Environment.SetEnvironmentVariable("GS_SCENE_PROVIDER_3D", "1");
        Environment.SetEnvironmentVariable("GS_SCENE_PROVIDER_2D", "0");
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "config"));
        GammaSandbox.Program.BuildAvaloniaApp().SetupWithoutStarting();

        var main = new GammaSandbox.MainWindow();
        var vm = (MainViewModel)main.DataContext!;
        try
        {
            Show(main, 1280, 850);
            Find<TabControl>(main, "MainTabControl").SelectedIndex = 1;
            var viewport = Find<EventDisplay3DControl>(main, "EventDisplay3D");
            var dock = Find<ViewportHudDock>(main, "ViewportDock3D");
            CheckViewportPointerRouting(main, viewport, dock.FindControl<Button>("BtnThemeColors")!, vm);

            var setup = new ExperimentSetupDialog(vm, SetupSection.Source);
            try
            {
                Show(setup, 1280, 850);
                Find<RadioButton>(setup, "Preview3DButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var draft = Find<EventDisplay3DControl>(setup, "Dialog3DPreview");
                Require(draft.IsPureGeometryPreview, "Setup must remain a geometry-only preview");
                CheckViewportPointerRouting(setup, draft, Find<Button>(setup, "PreviewColors"), setup.WorkingViewModel);
                Require(viewport.GeometryStyle == NativeGeometryStyle.Scientific, "The draft style changed the main viewport");
            }
            finally { setup.Close(); }
        }
        finally { main.Close(); Pump(100); }
    }

    private static void CheckViewportPointerRouting(Window root, EventDisplay3DControl view, Button appearance, MainViewModel vm)
    {
        Until(() => view.IsNativeSoftware3DVisible, $"{view.Name} native software preview");
        view.SetGeometryStyle(NativeGeometryStyle.Lit);
        view.ResetView();
        Pump(100);
        var canvas = Position(root, view, new Point(view.Bounds.Width / 2, view.Bounds.Height / 2));
        var dragEnd = canvas + new Vector(27, 19);
        using var pointer = new Avalonia.Input.Pointer(74, PointerType.Mouse, true);

        void Press(Point point, RawInputModifiers modifiers, PointerUpdateKind kind, int clickCount = 1,
            TopLevel? target = null, InputElement? hit = null)
        {
            target ??= root;
            // Use the real hit target and mirror Avalonia's implicit mouse capture before routing the press.
            var source = hit ?? (InputElement?)target.InputHitTest(point)
                ?? throw new InvalidOperationException($"No {target.GetType().Name} hit target at {point}");
            pointer.Capture(source);
            source.RaiseEvent(new PointerPressedEventArgs(source, pointer, target, point, 0,
                new PointerPointProperties(modifiers, kind), KeyModifiers.None, clickCount));
        }

        void Release(Point point, PointerUpdateKind kind, MouseButton button, TopLevel? target = null)
        {
            var source = (InputElement)pointer.Captured!;
            source.RaiseEvent(new PointerReleasedEventArgs(source, pointer, target ?? root, point, 0,
                new PointerPointProperties(RawInputModifiers.None, kind), KeyModifiers.None, button));
            Require(pointer.Captured != view, $"{view.Name}: canvas kept capture after release");
            pointer.Capture(null);
        }

        void Click(Point point, int clickCount = 1)
        {
            Press(point, RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed, clickCount);
            Release(point, PointerUpdateKind.LeftButtonReleased, MouseButton.Left);
        }

        void Scroll(Point point, TopLevel? target = null, InputElement? hit = null)
        {
            target ??= root;
            var source = hit ?? (InputElement)target.InputHitTest(point)!;
            source.RaiseEvent(new PointerWheelEventArgs(source, pointer, target, point, 0,
                new PointerPointProperties(), KeyModifiers.None, new Vector(0, 1)));
        }

        T CameraField<T>(string name) => (T)typeof(EventDisplay3DControl)
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(view)!;

        var initialDistance = view.CameraDistance;
        var initialYaw = CameraField<float>("_yaw");
        Click(Position(root, appearance, new Point(appearance.Bounds.Width / 2, appearance.Bounds.Height / 2)));
        var flyout = (Flyout)appearance.Flyout!;
        var picker = ((ColorThemePickerControl)flyout.Content!).FindControl<ComboBox>("GeometryStyleSelector")!;
        Until(() => flyout.IsOpen && picker.IsEffectivelyVisible && picker.Bounds.Width > 0 && picker.Bounds.Height > 0,
            "appearance flyout layout");
        Require(!view.GetVisualChildren().OfType<ComboBox>().Any() &&
            picker.Items.Count == NativeGeometryStyles.Supported.Length &&
            picker.Items.OfType<ComboBoxItem>().All(i => !string.Equals(i.Content?.ToString(), "Classic reference", StringComparison.OrdinalIgnoreCase)) &&
            picker.SelectedItem is ComboBoxItem { Tag: NativeGeometryStyle currentStyle } &&
            currentStyle == view.GeometryStyle,
            $"{view.Name}: style is on the canvas, included Classic reference, or the flyout missed the current choice");
        var popup = TopLevel.GetTopLevel(picker)!;
        var pickerLocal = new Point(picker.Bounds.Width / 2, picker.Bounds.Height / 2);
        var pickerPoint = picker.TranslatePoint(pickerLocal, popup)!.Value;
        // The non-activated test popup has no platform hit target. Route from its actual picker.
        Press(pickerPoint, RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed, target: popup, hit: picker);
        Require(pointer.Captured is Visual captured && captured.GetSelfAndVisualAncestors().Contains(picker),
            $"{view.Name}: picker press lost capture to the viewport");
        Release(pickerPoint, PointerUpdateKind.LeftButtonReleased, MouseButton.Left, popup);
        Require(picker.IsDropDownOpen && view.CameraDistance == initialDistance,
            $"{view.Name}: the first click did not open the style picker cleanly");
        picker.IsDropDownOpen = false;
        Pump(60);
        Scroll(pickerPoint, popup, picker);
        Require(view.CameraDistance == initialDistance, $"{view.Name}: wheel over style picker zoomed the camera");
        var targetStyle = view.IsPureGeometryPreview ? NativeGeometryStyle.Wireframe : NativeGeometryStyle.Scientific;
        picker.SelectedItem = picker.Items.OfType<ComboBoxItem>().Single(i => i.Tag is NativeGeometryStyle s && s == targetStyle);
        Require(view.GeometryStyle == targetStyle, $"{view.Name}: style selection did not apply");
        flyout.Hide();
        Pump(60);

        foreach (var (down, up, modifiers, button) in new[]
        {
            (PointerUpdateKind.LeftButtonPressed, PointerUpdateKind.LeftButtonReleased, RawInputModifiers.LeftMouseButton, MouseButton.Left),
            (PointerUpdateKind.RightButtonPressed, PointerUpdateKind.RightButtonReleased, RawInputModifiers.RightMouseButton, MouseButton.Right),
            (PointerUpdateKind.MiddleButtonPressed, PointerUpdateKind.MiddleButtonReleased, RawInputModifiers.MiddleMouseButton, MouseButton.Middle)
        })
        {
            view.ResetView();
            Press(canvas, modifiers, down);
            Require(pointer.Captured == view, $"{view.Name}: {button} drag did not capture the canvas");
            view.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, view, pointer, root, dragEnd, 0,
                new PointerPointProperties(modifiers, PointerUpdateKind.Other), KeyModifiers.None));
            Release(dragEnd, up, button);
            var orbited = CameraField<float>("_yaw") != initialYaw;
            var panned = CameraField<Vector3>("_panOffset") != Vector3.Zero;
            Require(button == MouseButton.Left ? orbited && !panned : panned && !orbited,
                $"{view.Name}: {button} drag did not update the expected camera coordinates");
        }

        Scroll(canvas);
        Require(view.CameraDistance < initialDistance, $"{view.Name}: canvas wheel did not zoom");

        if (!view.IsPureGeometryPreview)
        {
            bool showGammas = vm.ShowGammas;
            Click(Position(root, view, new Point(view.Bounds.Width - 130, 60)));
            Require(vm.ShowGammas != showGammas, "Main legend click did not toggle the photon filter");
            vm.ShowGammas = showGammas;
        }

        Click(canvas, clickCount: 2);
        Require(view.CameraDistance == initialDistance && CameraField<float>("_yaw") == initialYaw &&
            CameraField<Vector3>("_panOffset") == Vector3.Zero, $"{view.Name}: double-click did not reset the camera");
        Console.WriteLine($"PASS {view.Name}: first-click picker, style, orbit, right/middle pan, wheel and reset" +
            (view.IsPureGeometryPreview ? "." : ", and particle legend."));
    }
}
