#include "DetectorConstruction.hh"
#include "G4Box.hh"
#include "G4Tubs.hh"
#include "G4SubtractionSolid.hh"
#include "G4LogicalVolume.hh"
#include "G4PVPlacement.hh"
#include "G4SystemOfUnits.hh"

// Independent path: physical dimensions include inactive host layers. +z is the entrance.
// Inactive host is a mother volume containing the active sensitive daughter.
G4VPhysicalVolume* DetectorConstruction::ConstructIndependentGeometry(G4LogicalVolume* world) {
    bool box=fConfig.shape=="rectangular", well=fConfig.topology=="well_type";
    const auto r=fConfig.radius_mm*mm;
    const auto x=(box ? fConfig.width_mm/2 : fConfig.radius_mm)*mm;
    const auto y=(box ? fConfig.height_mm/2 : fConfig.radius_mm)*mm;
    const auto h=(box ? fConfig.thickness_mm : fConfig.length_mm)*mm;
    const auto side=fConfig.side_dead_layer_mm*mm, front=fConfig.front_dead_layer_mm*mm, rear=fConfig.rear_dead_layer_mm*mm;
    const auto casing=fAlThickness, win=fWindowThickness;
    const auto radiusWell=fConfig.well.radius_mm*mm, depth=fConfig.well.depth_mm*mm, liner=fConfig.well.liner_thickness_mm*mm;
    const auto zBottom=h/2-depth;
    auto solid=[&](const G4String& name,G4double hx,G4double hy,G4double length)->G4VSolid* {
        if(box) return new G4Box(name,hx,hy,length/2);
        return new G4Tubs(name,0,hx,length/2,0,CLHEP::twopi);
    };
    auto cutWell=[&](G4VSolid* base,const G4String& name,G4double rw,G4double bottom,G4double top)->G4VSolid* {
        auto hole=new G4Tubs(name+"Cut",0,rw,(top-bottom+mm)/2,0,CLHEP::twopi);
        return new G4SubtractionSolid(name,base,hole,nullptr,G4ThreeVector(0,0,(top+bottom+mm)/2));
    };
    const auto envMid=(win-casing)/2;
    G4VSolid* env=solid("DetectorEnvelope_Base",x+casing,y+casing,h+casing+win);
    if(well) env=cutWell(env,"DetectorEnvelope_Well",radiusWell,zBottom-envMid,h/2+win-envMid);
    auto envLog=new G4LogicalVolume(env,fVacuumMaterial,"DetectorEnvelope_Log");
    PlaceMasterEnvelope(envLog,world,envMid);
    auto place=[&](G4LogicalVolume* log,const G4String& name,double z) {return new G4PVPlacement(nullptr,G4ThreeVector(0,0,z-envMid),log,name,envLog,false,0,false);};
    G4VSolid* host=solid("InactiveHost_Base",x,y,h);
    if(well) host=cutWell(host,"InactiveHost_Well",radiusWell+liner,zBottom-liner,h/2);
    auto hostLog=new G4LogicalVolume(host,fDetectorMaterial,"InactiveHost_Log");
    place(hostLog,"InactiveHost_Phys",0);
    const auto activeMid=(rear-front)/2;
    G4VSolid* active=solid("Active_Base",x-side,y-side,h-front-rear);
    if(well) active=cutWell(active,"Active_Well",radiusWell+liner+front,zBottom-liner-front-activeMid,h/2-activeMid);
    fCrystalVolume=new G4LogicalVolume(active,fDetectorMaterial,"Crystal_Log");
    new G4PVPlacement(nullptr,G4ThreeVector(0,0,activeMid),fCrystalVolume,"Crystal_Phys",hostLog,false,0,false);
    if(casing>0) {
        auto outer=solid("Housing_Outer",x+casing,y+casing,h);
        auto inner=solid("Housing_Inner",x,y,h+mm);
        auto shell=new G4SubtractionSolid("Housing_Shell",outer,inner);
        place(new G4LogicalVolume(shell,fAlMaterial,"Housing_Log"),"Housing_Phys",0);
        place(new G4LogicalVolume(solid("Backplate",x+casing,y+casing,casing),fAlMaterial,"Backplate_Log"),"Backplate_Phys",-h/2-casing/2);
    }
    if(win>0) {
        G4VSolid* window=solid("EntranceWindow",x+casing,y+casing,win);
        if(well) window=cutWell(window,"Window_Well",radiusWell+liner,-win/2,win/2);
        place(new G4LogicalVolume(window,ResolveStructuralMaterial(fConfig.window_material),"EntranceWindow_Log"),"EntranceWindow_Phys",h/2+win/2);
    }
    if(well && liner>0) {
        // Clear cavity dimensions precede the liner; shell lies outside the clear cavity.
        auto tube=new G4Tubs("WellLiner_Side",radiusWell,radiusWell+liner,(depth+win)/2,0,CLHEP::twopi);
        place(new G4LogicalVolume(tube,ResolveStructuralMaterial(fConfig.well.liner_material),"WellLiner_Log"),"WellLiner_Phys",(zBottom+h/2+win)/2);
        auto bottom=new G4Tubs("WellLiner_Bottom",0,radiusWell+liner,liner/2,0,CLHEP::twopi);
        place(new G4LogicalVolume(bottom,ResolveStructuralMaterial(fConfig.well.liner_material),"WellBottom_Log"),"WellBottom_Phys",zBottom-liner/2);
    }
    return nullptr;
}
