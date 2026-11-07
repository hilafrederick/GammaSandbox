using System;
using System.Collections.Generic;
using System.Numerics;
using Avalonia.Media;
using GammaSandbox.ViewModels;

namespace GammaSandbox.Views;

public partial class EventDisplay3DControl
{
    private void AddExpandedCoaxial(List<RenderFacet> back,List<RenderFacet> front,CameraProjection cam,MainViewModel vm,Matrix4x4 transform)
    {
        float r=(float)vm.DetectorRadiusMm,h=(float)vm.DetectorLengthMm,t=(float)vm.CoaxialOuterDeadLayerMm;
        float rear=-h/2,top=h/2,outerTop=top+t,cupR=r+t+0.8f,cupBot=outerTop-105,hookBot=cupBot-3;
        float vacR=cupR+6.2f,vacTop=outerTop+6.5f,vacBot=hookBot-25;
        var houseBase = vm.ColorSettings?.CryostatColor ?? Color.FromRgb(148, 163, 184);
        var passive = Color.FromArgb(22, houseBase.R, houseBase.G, houseBase.B);
        var dead = Color.FromArgb(26, 100, 116, 139);
        var cuBase = vm.ColorSettings?.ShieldCopperColor ?? Color.FromRgb(180, 83, 9);
        var copper = Color.FromArgb(65, cuBase.R, cuBase.G, cuBase.B);
        var (active,pen)=GetCrystalTheme(vm);
        void Cylinder(float radius,float z1,float z2,Color color,bool cap=true,bool bottomCap=true) => AddCylinderFacets(back,front,cam,radius,z1,z2,color,null,cap,bottomCap,32,transform);
        if(ShowHousing)
        {
            Cylinder(vacR+(float)vm.CasingThicknessMm,vacBot-(float)vm.CasingThicknessMm,vacTop+(float)vm.WindowThicknessMm,passive);
            Cylinder(cupR,cupBot,outerTop,copper,false); Cylinder(cupR,hookBot,cupBot,copper);
        }
        if(!ShowCrystal) return;
        float bullet=(float)vm.CoaxialBulletRadiusMm,centerR=r-bullet,centerZ=top-bullet;
        void Profile(float radius,float curve,float boreRadius,Color color)
        {
            Cylinder(radius,rear,centerZ,color,false,false);
            AddFrustumFacets(back,front,cam,boreRadius,radius,rear,rear,color,null,32,transform);
            float previousR=radius,previousZ=centerZ;
            for(int i=1;i<=16;i++)
            {
                double a=i*Math.PI/32;
                float currentR=centerR+curve*(float)Math.Cos(a),currentZ=centerZ+curve*(float)Math.Sin(a);
                AddFrustumFacets(back,front,cam,previousR,currentR,previousZ,currentZ,color,null,32,transform);
                previousR=currentR;previousZ=currentZ;
            }
            Cylinder(centerR,previousZ,previousZ,color);
        }
        Profile(r+t,bullet+t,(float)vm.CoaxialCoreRadiusMm,dead); Profile(r,bullet,(float)(vm.CoaxialCoreRadiusMm+vm.CoaxialInnerDeadLayerMm),active);
        void Bore(float radius,float depth,float round,Color color)
        {
            float apex=rear+depth,chord=apex-round+(float)Math.Sqrt(round*round-radius*radius);
            Cylinder(radius,rear,chord,color,false,false);
            float previousR=radius,previousZ=chord;
            for(int i=1;i<=16;i++)
            {
                float currentR=radius*(1-i/16f),currentZ=apex-round+(float)Math.Sqrt(round*round-currentR*currentR);
                AddFrustumFacets(back,front,cam,previousR,currentR,previousZ,currentZ,color,null,24,transform);
                previousR=currentR;previousZ=currentZ;
            }
        }
        float inner=(float)vm.CoaxialInnerDeadLayerMm;
        Bore((float)vm.CoaxialCoreRadiusMm+inner,(float)vm.CoaxialCoreDepthMm+inner,(float)vm.CoaxialBoreTipRadiusMm+inner,dead);
        Bore((float)vm.CoaxialCoreRadiusMm,(float)vm.CoaxialCoreDepthMm,(float)vm.CoaxialBoreTipRadiusMm,Color.FromArgb(35,15,23,42));
        Cylinder((float)vm.CoaxialContactPinRadiusMm,rear,rear+(float)vm.CoaxialContactPinLengthMm,copper);
        AddCylinderFacets(back,front,cam,r,rear,centerZ,Color.FromArgb(0,0,0,0),pen,false,false,32,transform);
    }

    private void AddIndependentDetector(List<RenderFacet> back,List<RenderFacet> front,CameraProjection cam,MainViewModel vm,Matrix4x4 transform)
    {
        float x=(float)(vm.IsRectangular ? vm.WidthMm/2 : vm.DetectorRadiusMm);
        float y=(float)(vm.IsRectangular ? vm.HeightMm/2 : vm.DetectorRadiusMm);
        float h=(float)(vm.IsRectangular ? vm.ThicknessMm : vm.DetectorLengthMm);
        float c=(float)vm.CasingThicknessMm, w=(float)(vm.WindowThicknessMm>=0 ? vm.WindowThicknessMm : c);
        var houseBase = vm.ColorSettings?.HousingColor ?? Color.FromRgb(148, 163, 184);
        var passive = Color.FromArgb(24, houseBase.R, houseBase.G, houseBase.B);
        var dead=Color.FromArgb(22,100,116,139);
        var (active,pen)=GetCrystalTheme(vm);
        void Body(float hx,float hy,float z1,float z2,Color color,IPen? edge=null,bool cap=true)
        {
            if(vm.IsRectangular) AddBoxFacets(back,front,cam,-hx,hx,-hy,hy,z1,z2,color,edge,transform);
            else AddCylinderFacets(back,front,cam,hx,z1,z2,color,edge,cap,true,32,transform);
        }
        void Ring(float outer,float inner,float z,Color color) => AddFrustumFacets(back,front,cam,outer,inner,z,z,color,null,32,transform);
        float well=(float)vm.WellRadiusMm, liner=(float)vm.WellLinerThicknessMm, bottom=h/2-(float)vm.WellDepthMm;
        if(ShowHousing)
        {
            Body(x+c,y+c,-h/2-c,h/2+w,passive,null,!vm.IsWellType);
            if(vm.IsWellType)
            {
                Ring(x+c,well,h/2+w,passive);
                AddCylinderFacets(back,front,cam,well,bottom,h/2+w,Color.FromArgb(60,148,163,184),null,false,true,32,transform);
                AddCylinderFacets(back,front,cam,well+liner,bottom-liner,h/2+w,passive,null,false,true,32,transform);
            }
        }
        if(ShowCrystal)
        {
            Body(x,y,-h/2,h/2,dead,null,!vm.IsWellType);
            float ax=x-(float)vm.SideDeadLayerMm, ay=y-(float)vm.SideDeadLayerMm;
            float z1=-h/2+(float)vm.RearDeadLayerMm, z2=h/2-(float)vm.FrontDeadLayerMm;
            Body(ax,ay,z1,z2,active,vm.IsRectangular ? pen : null,!vm.IsWellType);
            if(vm.IsWellType)
            {
                Ring(ax,well+liner+(float)vm.FrontDeadLayerMm,z2,active);
                AddCylinderFacets(back,front,cam,well+liner+(float)vm.FrontDeadLayerMm,bottom-liner-(float)vm.FrontDeadLayerMm,z2,dead,null,false,true,32,transform);
            }
            if(!vm.IsRectangular) DrawCylinderContoursForIndependent();
            void DrawCylinderContoursForIndependent()
            {
                // Facet edge outlines are bounded and remain visible through the passive shell.
                AddCylinderFacets(back,front,cam,ax,z1,z2,Color.FromArgb(0,0,0,0),pen,false,false,32,transform);
            }
        }
    }
}
