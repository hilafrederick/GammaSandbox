using System;
using Avalonia;
using Avalonia.Media;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class DetectorSchematicControl
{
    private static void DrawExpandedCoaxial(DrawingContext context,Func<double,double,Point> screen,MainViewModel vm)
    {
        double r=vm.DetectorRadiusMm,h=vm.DetectorLengthMm,t=vm.CoaxialOuterDeadLayerMm;
        double front=h/2,rear=-h/2,outer=r+t,outerTop=front+t;
        double cupR=outer+0.8,cupBot=outerTop-105,hookBot=cupBot-3;
        double vacuumR=cupR+6.2,vacuumTop=outerTop+6.5,vacuumBot=hookBot-25;
        double casing=vm.CasingThicknessMm,window=vm.WindowThicknessMm;
        void Rect(double x1,double x2,double z1,double z2,IBrush fill) => context.DrawRectangle(fill,null,new Rect(screen(x1,z2),screen(x2,z1)));
        Rect(-vacuumR-casing,vacuumR+casing,vacuumBot-casing,vacuumTop+window,Brushes.SlateGray);
        Rect(-vacuumR,vacuumR,vacuumBot,vacuumTop,new SolidColorBrush(Color.Parse("#090D16")));
        Rect(-cupR,-outer,cupBot,outerTop,Brushes.DarkOrange); Rect(outer,cupR,cupBot,outerTop,Brushes.DarkOrange);
        Rect(-cupR,cupR,hookBot,cupBot,Brushes.DarkOrange);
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
        Profile(outer,outerTop,bullet+t,Brushes.SlateGray);
        Profile(r,front,bullet,GetCrystalBrush(vm.DetectorMaterial));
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
        Bore(vm.CoaxialCoreRadiusMm+inner,vm.CoaxialCoreDepthMm+inner,vm.CoaxialBoreTipRadiusMm+inner,Brushes.SlateGray);
        Bore(vm.CoaxialCoreRadiusMm,vm.CoaxialCoreDepthMm,vm.CoaxialBoreTipRadiusMm,new SolidColorBrush(Color.Parse("#090D16")));
        Rect(-vm.CoaxialContactPinRadiusMm,vm.CoaxialContactPinRadiusMm,rear,rear+vm.CoaxialContactPinLengthMm,Brushes.DarkOrange);
    }
}
