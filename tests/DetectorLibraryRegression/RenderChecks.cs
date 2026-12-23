using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using GammaSandbox.ViewModels;
using GammaSandbox.Views;

static class RenderChecks
{
    public static void Run(string root, bool capture = false, string? outputDirectory = null)
    {
        AppBuilder.Configure<Application>().UsePlatformDetect().SetupWithoutStarting();
        string dir = outputDirectory ?? Path.Combine(root, "artifacts/phase2/render");
        Directory.CreateDirectory(dir);
        var differences = new List<string>();
        var vm=new MainViewModel();
        foreach(var p in MainViewModel.Presets.Where(p=>!p.IsCustom))
        {
            vm.SelectedDetectorPresetId=p.Id;
            foreach(var (name,control) in new (string,Control)[]{("2d",new DetectorSchematicControl {DataContext=vm}),("3d",new EventDisplay3DControl{DataContext=vm})})
            {
                control.Measure(new Size(900,700)); control.Arrange(new Rect(0,0,900,700));
                using var target=new RenderTargetBitmap(new PixelSize(900,700),new Vector(96,96));
                target.Render(control); target.Save(Path.Combine(dir,p.Id+"-"+name+".png"));
                if(p.Id is "nai-3x3" or "hpge-bulletized")
                {
                    int index=p.Id=="nai-3x3" ? 0 : 3;
                    var baselinePath = Path.Combine(root, $"tests/DetectorLibraryRegression/baseline/visual-{index}-{name}.png");
                    if (capture) target.Save(baselinePath);
                    else
                    {
                        using var bytes=new MemoryStream(); target.Save(bytes);
                        if (!bytes.ToArray().SequenceEqual(File.ReadAllBytes(baselinePath)))
                            differences.Add($"{p.Id} {name}");
                    }
                }
            }
        }
        Console.WriteLine("Rendered 2D/3D representations for every built-in preset.");
        if (differences.Count > 0)
            throw new Exception("Protected visuals changed: " + string.Join(", ", differences));
    }
}

