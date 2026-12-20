"""Build industrial rigs from the 24 mm family and keep its small rear port."""
from pathlib import Path
import bpy, json, uuid
from mathutils import Matrix,Vector

base=Path(__file__).resolve().parent
assets=base.parent/'Mod/HaxTethers/Assets'
project=uuid.UUID(json.loads((assets.parent/'HaxTethers.vrgproj').read_text())['$Value']['ProjectID']['Guid'])
def identity(name):return str(uuid.uuid5(project,name))
def write(path,data):
    path.write_text(json.dumps(data,indent=2,ensure_ascii=False)+'\n',encoding='utf8')
for kind in ('Guide','TowPoint','Winch'):
    small=kind+'24'
    large=kind+'80'
    folder=assets/large
    folder.mkdir(exist_ok=True)
    src=assets/small
    files=[assets/(small+'.meta'),*src.glob('*.meta'),src/'Geometry'/(small+'.model.meta')]
    mapping={}
    for path in files:
        relative=path.relative_to(assets).as_posix().replace(small,large)
        doc=json.loads(path.read_text())
        new=identity(relative[:-5])
        mapping[doc['$Value']['AssetID']]=new
        doc['$Value']['AssetID']=new
        if path.parent!=src/'Geometry':write(assets/relative,doc)
    for path in src.glob('*.def*'):
        if path.suffix!='.def':continue
        data=path.read_text().replace(small,large)
        for a,b in mapping.items():data=data.replace(a,b)
        doc=json.loads(data)
        doc['$Value']['OrderingPriority']+=3
        write(folder/path.name.replace(small,large),doc)
    for path in src.glob('*.partialdef'):
        data=path.read_text().replace(small,large)
        for a,b in mapping.items():data=data.replace(a,b)
        doc=json.loads(data)
        target=doc['$Value']['Manipulator']
        if 'Dummies' in target:
            for change in target['Dummies']['Changed']:
                hit=change['Value']
                if hit.get('Name') not in ('HaxWinchGrab','HaxTowAttach'):continue
                pos=hit['Transform']['Transform']['Position']
                pos['Y']=-.442 if kind=='Winch' else -.4078
                pos['Z']=-.76
                hit['Scale']={'X':.54,'Y':.54,'Z':.66}
        write(folder/path.name.replace(small,large),doc)
        if kind=='Winch':print('INDUSTRIAL',path.stem,target['Guid'],flush=True)
    rig=base/'blocks/Tethers'
    bpy.ops.wm.open_mainfile(filepath=str(rig/(small+'.blend')))
    scene=bpy.context.scene
    scene.frame_set(1)
    scene.name=large
    scene['line_mm']=80
    scene['width_m']*=2
    anchor=-.206 if kind=='Guide' else -.25
    transform=Matrix.Translation(Vector((0,0,-anchor)))@Matrix.Scale(2,4)
    rear=('Manifold','Seal','Small port surround','Feeder','Roller','Recess','ID','Bridge','Screw')
    for obj in scene.objects:
        if obj.type=='CURVE' and obj.name.startswith(('Wound line','Leader','Core')):
            obj.data.bevel_depth*=80/48
        if obj.type=='FONT':
            obj.data.body=obj.data.body.replace('24','80')
        if obj.parent:continue
        if kind!='Guide' and obj.name.startswith(rear) and obj.location.z<-.18:continue
        obj.matrix_world=transform@obj.matrix_world
    bpy.context.view_layer.update()
    bpy.ops.wm.save_as_mainfile(filepath=str(rig/(large+'.blend')),compress=True)
