using System;
using Avalonia;
using Avalonia.Media;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class DetectorSchematicControl
{
    private void DrawExpandedCoaxial(DrawingContext context,Func<double,double,Point> screen,MainViewModel vm)
    {
        double r=vm.DetectorRadiusMm,h=vm.DetectorLengthMm,t=vm.CoaxialOuterDeadLayerMm;
        double front=h/2,rear=-h/2,outer=r+t,outerTop=front+t;
        var dimensions=CoaxialDisplayDimensions.From(vm);
        double cupR=dimensions.CupRadius,cupBot=dimensions.CupBottomZ,hookBot=dimensions.HookBottomZ;
        double vacuumR=dimensions.VacuumRadius,vacuumTop=dimensions.VacuumTop,vacuumBot=dimensions.VacuumBottom;
        double casing=dimensions.SideThickness,window=dimensions.WindowThickness;
        void Rect(double x1,double x2,double z1,double z2,IBrush fill) => context.DrawRectangle(fill,null,new Rect(screen(x1,z2),screen(x2,z1)));
        var vacuum = PaletteBrush(vm.ColorSettings.BackgroundColor);
        var housing = PaletteBrush(vm.ColorSettings.HousingColor);
        var cryostat = PaletteBrush(vm.ColorSettings.CryostatColor);
        var copper = PaletteBrush(vm.ColorSettings.ShieldCopperColor);
        Rect(-vacuumR-casing,vacuumR+casing,vacuumBot-casing,vacuumTop,housing);
        Rect(-vacuumR-casing,vacuumR+casing,vacuumTop,vacuumTop+window,cryostat);
        Rect(-vacuumR,vacuumR,vacuumBot,vacuumTop,vacuum);
        Rect(-cupR,-outer,cupBot,outerTop,copper); Rect(outer,cupR,cupBot,outerTop,copper);
        Rect(-cupR,cupR,hookBot,cupBot,copper);
        double bullet=vm.CoaxialBulletRadiusMm,centerR=r-bullet,centerZ=front-bullet;
        void Profile(double radius,double top,double curve,IBrush fill)
        {
            var geometry=new StreamGeometry(); using(var g=geometry.Open())
            {
                g.BeginFigure(screen(radius,rear),true); g.LineTo(screen(radius,centerZ));
                for(int i=1;i<=16;i++) { double a=i*Math.PI/32; g.LineTo(screen(centerR+curve*Math.Cos(a),centerZ+curve*Math.Sin(a))); }
                g.LineTo(screen(-centerR,top));
                for(int i=15;i>=0;i--) { double a=i*Math.PI/32; g.LineTo(screen(-centerR-curve*Math.Cos(a),centerZ+curve*Math.Sin(a))); }
                g.LineTo(screen(-radius,rear)); g.EndFigure(true);
            }
            context.DrawGeometry(fill,new Pen(fill,1),geometry);
        }
        Profile(outer,outerTop,bullet+t,PaletteBrush(Brushes.SlateGray));
        Profile(r,front,bullet,GetCrystalBrush(vm.DetectorMaterial, vm));
        void Bore(double radius,double depth,double round,IBrush fill)
        {
            double apex=rear+depth;
            var geometry=new StreamGeometry(); using(var g=geometry.Open())
            {
                g.BeginFigure(screen(-radius,rear),true);
                for(int i=0;i<=32;i++) { double x=-radius+2*radius*i/32; g.LineTo(screen(x,apex-round+Math.Sqrt(round*round-x*x))); }
                g.LineTo(screen(radius,rear)); g.EndFigure(true);
            }
            context.DrawGeometry(fill,null,geometry);
        }
        double inner=vm.CoaxialInnerDeadLayerMm;
        Bore(vm.CoaxialCoreRadiusMm+inner,vm.CoaxialCoreDepthMm+inner,vm.CoaxialBoreTipRadiusMm+inner,PaletteBrush(Brushes.SlateGray));
        Bore(vm.CoaxialCoreRadiusMm,vm.CoaxialCoreDepthMm,vm.CoaxialBoreTipRadiusMm,vacuum);
        Rect(-vm.CoaxialContactPinRadiusMm,vm.CoaxialContactPinRadiusMm,rear,rear+vm.CoaxialContactPinLengthMm,copper);
    }
}
