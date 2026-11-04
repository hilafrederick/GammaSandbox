"""Capture before editing; check authoritative native constructors/materials and response/scoring later."""
import hashlib, json, pathlib, sys
root=pathlib.Path(__file__).resolve().parents[2]
guards={
 'GammaSandbox/native/g4_worker_nai/src/DetectorConstruction.cc': [
 ('    if (matName == "G4_SODIUM_IODIDE"', '    else if (matName == "G4_LANTHANUM_BROMIDE"'),
 ('G4VPhysicalVolume* DetectorConstruction::ConstructSolidCylinderGeometry', 'G4VPhysicalVolume* DetectorConstruction::ConstructWellTypeGeometry'),
 ('G4VPhysicalVolume* DetectorConstruction::ConstructCoaxialGeometry', 'void DetectorConstruction::ConstructVialGeometry')],
 'GammaSandbox/native/g4_worker_nai/src/SteppingAction.cc':[(None,None)],
 'GammaSandbox/native/g4_worker_nai/src/EventAction.cc':[(None,None)],
 'GammaSandbox/Models/SimulationModels.cs': [('    public class McaSpectrum',None)],
 'GammaSandbox/Views/DetectorSchematicControl.cs': [('        private static void DrawSolidCylinder(', '        private static void DrawWellType('), ('        private static void DrawCoaxial(', '        private static void DrawSource(')]
}
values={}
for file, regions in guards.items():
 s=(root/file).read_text(encoding='utf-8')
 for i,(start,end) in enumerate(regions):
  part=s[s.index(start) if start else 0:]
  if end: part=part[:part.index(end)]
  values[f'{file}:{i}']=hashlib.sha256(part.encode()).hexdigest()
p=root/'tests/DetectorLibraryRegression/baseline/source-hashes.json'
if '--capture' in sys.argv: p.write_bytes((json.dumps(values,indent=2)+'\n').encode('utf-8'))
else:
 expected=json.loads(p.read_text(encoding='utf-8'))
 assert values==expected, {k: (expected[k],v) for k,v in values.items() if v!=expected[k]}
 print('Protected source geometry/material, scoring and spectrum guards passed.')

