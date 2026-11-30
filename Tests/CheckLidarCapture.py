"""Run the production LiDAR snapshot method with controlled room/scanner data."""
from pathlib import Path
import json,re,shutil,subprocess,tempfile
root=Path(__file__).resolve().parent.parent
source=(root/'Assets/Scripts/LiDAR/LiDARScanner.Persistence.cs').read_text()
start=source.index('    public List<SaveGameData.SavedRoomScan> CaptureRoomScans(')
brace=source.index('{',start); depth=1; end=brace+1
while depth:
 depth+=(source[end]=='{')-(source[end]=='}'); end+=1
capture=source[start:end]
harness=r'''
using System;
using System.Collections.Generic;
using UnityEngine;
namespace UnityEngine {
 public struct Vector3 {
  public float x,y,z; public Vector3(float x,float y,float z){this.x=x;this.y=y;this.z=z;}
  public static Vector3 zero => new(0,0,0);
  public static bool operator ==(Vector3 a,Vector3 b)=>a.x==b.x&&a.y==b.y&&a.z==b.z;
  public static bool operator !=(Vector3 a,Vector3 b)=>!(a==b);
  public override bool Equals(object o)=>o is Vector3 v&&this==v;
  public override int GetHashCode()=>HashCode.Combine(x,y,z);
 }
 class Transform {public Vector3 InverseTransformPoint(Vector3 v)=>v; public Vector3 InverseTransformDirection(Vector3 v)=>v;}
}
class Enemy {public bool Resolved;public string ScanSurfaceSignature="shape";}
class RoomNode {public string Id="R01";public Enemy enemy;public Transform transform=new();}
class DungeonGenerator {public string GetRoomId(RoomNode room)=>room.Id;}
class SaveGameData {public class SavedRoomScan {public string roomId,points,enemySurfaceSignature;}}
class Surface {public int TriangleIndex;public Vector3 BarycentricCoordinate;}
class SurfacePointAttachment {public bool IsAnimatedEnemy;public int PointIndex;public Enemy Enemy;public Surface EnemySurface=new();}
class Data {public List<Vector3> Positions=new(),Normals=new();public List<float> PointSizes=new();public List<SurfacePointAttachment> SurfaceAttachments=new();}
class LiDARScanner {
 readonly Dictionary<RoomNode,Data> _roomScans=new();
 static readonly Vector3 HiddenPosition=new(0,-100000,0);
 void EnsurePersistenceReady(){}
 public Data Setup(){var d=new Data();_roomScans[new RoomNode()]=d;return d;}
 @METHOD@
}
class Program {
 static int checks;
 static void Check(bool b,string why){if(!b)throw new Exception(why);checks++;}
 static void Add(Data d,Vector3 pos,float size){d.Positions.Add(pos);d.Normals.Add(new(0,1,0));d.PointSizes.Add(size);}
 static void Main(){
  var scanner=new LiDARScanner();var data=scanner.Setup();var dungeon=new DungeonGenerator();
  Add(data,new(1,2,3),1);Add(data,new(0,-100000,0),0);
  var scans=scanner.CaptureRoomScans(dungeon);
  Check(scans.Count==1,"A valid room must survive tombstone filtering");
  var points=LidarScanCodec.Decode(scans[0].points,10);
  Check(points.Count==1&&points[0].position==new Vector3(1,2,3),"Retired points must be omitted without losing visible geometry");
  data.PointSizes[0]=0;
  try{scanner.CaptureRoomScans(dungeon);throw new Exception("Ordinary zero-size corruption accepted");}catch(FormatException){checks++;}
  data.PointSizes[0]=float.NaN;
  try{scanner.CaptureRoomScans(dungeon);throw new Exception("NaN corruption accepted");}catch(FormatException){checks++;}
  data.PointSizes[0]=-1;
  try{scanner.CaptureRoomScans(dungeon);throw new Exception("Negative size accepted");}catch(FormatException){checks++;}
  data.PointSizes[0]=0;data.Positions[0]=new(0,-100000,0);
  Check(scanner.CaptureRoomScans(dungeon).Count==0,"A room containing only retired points should not emit a payload");
  Console.WriteLine("PASS: "+checks+" LiDAR capture regression checks.");
 }
}
'''.replace('@METHOD@',capture)
dotnet = Path(shutil.which('dotnet')).resolve()
def version_key(name):
    return tuple(int(part) for part in re.findall(r'\d+', name))
sdk = max((dotnet.parent / 'sdk').glob('*/Roslyn/bincore/csc.dll'), key=lambda p: version_key(p.parents[2].name))
refs = max((dotnet.parent / 'packs/Microsoft.NETCore.App.Ref').glob('*/ref/net*'), key=lambda p: version_key(p.name))
major = refs.name.removeprefix('net').split('.')[0]
runtime = max((dotnet.parent / 'shared/Microsoft.NETCore.App').glob(major + '.*'), key=lambda p: version_key(p.name)).name
temp = Path(tempfile.mkdtemp(prefix='labagi-lidar-capture-'))
cs = temp / 'Checks.cs'
cs.write_text(harness)
out = temp / 'Checks.dll'
rsp = temp / 'Checks.rsp'
rsp.write_text('\n'.join(['-nologo', '-nowarn:0649', '-target:exe', f'-out:"{out}"'] + [f'-r:"{p}"' for p in refs.glob('*.dll')] + [f'"{cs}"', f'"{root / "Assets/Scripts/Saving/LidarScanCodec.cs"}"']))
subprocess.run([str(dotnet), str(sdk), '@' + str(rsp)], check=True)
out.with_suffix('.runtimeconfig.json').write_text(json.dumps({'runtimeOptions': {'tfm': refs.name, 'framework': {'name': 'Microsoft.NETCore.App', 'version': runtime}}}))
subprocess.run([str(dotnet), str(out)], check=True)
