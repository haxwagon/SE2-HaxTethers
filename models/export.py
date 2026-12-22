"""Export assembled static placement meshes. Source rigs stay in the original .blend files."""
from pathlib import Path
import bpy, json, uuid, math, struct
from mathutils import Vector

root=Path(__file__).resolve().parents[1]
project=next((root/'Mod').glob('*/*.vrgproj'))
assets=project.parent/'Assets'
namespace=uuid.UUID(json.loads(project.read_text())['$Value']['ProjectID']['Guid'])
materials={
 'PaintedMetalColorable':'be89c5c3-25ce-42e9-93f9-72ba32c3d8a7',
 'PaintedMetalDarker':'cb933a73-bce4-4224-a7d8-c5083935dac8',
 'PaintedMetalGrey':'9db1117a-b2a1-4fa1-a536-19a35139c3fc',
 'PaintedMetalYellow':'d74fe97a-dbf1-4b0f-8e1b-90f6fa3b1b27',
 'Chrome':'3312f76c-b118-4616-bd95-adfb9b59a996',
 'EmissiveWhite':'8ffced10-c911-4a5a-921f-075ee31ca2cc'}
def identity(key):return str(uuid.uuid5(namespace,key))
def write(path,doc):path.write_text(json.dumps(doc,indent=2)+'\n',encoding='utf8')
def metadata(path):
    uid=identity(path.relative_to(assets).as_posix())
    write(Path(str(path)+'.meta'),{'$Bundles':{'System.Runtime':'1.0.0.0','VRage':'4.1.1.97'},'$Type':'VRage:Keen.VRage.ContentPipeline.Metafiles.MetaData','$Value':{'AssetID':uid,'InternalItems':[]}})
    return '{G}'+uid
def collision(path,boxes):
    blob=bytearray()
    bodies={'physicsMaterials':[{'staticFriction':.5,'dynamicFriction':.5,'restitution':0}]}
    shapes={'colliders':[]}
    extensions={'MSFT_collision_primitives':shapes,'MSFT_rigid_bodies':bodies}
    doc={'asset':{'version':'2.0'},'extensionsUsed':list(extensions),'extensions':extensions,
         'scene':0,'scenes':[{'nodes':list(range(len(boxes)))}],'nodes':[],'meshes':[],'accessors':[],'bufferViews':[]}
    for i,(position,size) in enumerate(boxes):
        x,y,z=[n/2 for n in size]
        corners=[(a,b,c) for c in (-z,z) for a,b in [(-x,-y),(x,-y),(x,y),(-x,y)]]
        indices=[0,2,1,0,3,2,4,5,6,4,6,7]
        for j in range(4):
            k=(j+1)%4
            indices.extend((j,k,k+4,j,k+4,j+4))
        for pt in corners:blob.extend(struct.pack('<3f',*pt))
        blob.extend(struct.pack('<36H',*indices))
        doc['bufferViews'].extend([{'buffer':0,'byteOffset':len(blob)-168,'byteLength':96,'target':34962},
                                   {'buffer':0,'byteOffset':len(blob)-72,'byteLength':72,'target':34963}])
        doc['accessors'].extend([{'bufferView':i*2,'componentType':5126,'count':8,'type':'VEC3','min':[-x,-y,-z],'max':[x,y,z]},
                                 {'bufferView':i*2+1,'componentType':5123,'count':36,'type':'SCALAR'}])
        doc['meshes'].append({'name':'Section'+str(i),'primitives':[{'attributes':{'POSITION':i*2},'indices':i*2+1}]})
        shapes['colliders'].append({'collisionSystems':['System_0'],'collideWithSystems':['System_0'],'convex':{'mesh':i}})
        doc['nodes'].append({'mesh':i,'name':'Collision_'+str(i),'translation':position,
            'extensions':{'MSFT_rigid_bodies':{'rigidBody':{'inverseMass':1},'collider':i,'physicsMaterial':0}}})
    binary=path.with_suffix('.bin')
    binary.write_bytes(blob)
    doc['buffers']=[{'byteLength':len(blob),'uri':binary.name}]
    write(path,doc)
    metadata(binary)
    return metadata(path)
def palette(material):
    if not material:return 'PaintedMetalColorable'
    r,g,b=material.diffuse_color[:3]
    if material.name.startswith('Status'):return 'EmissiveWhite'
    if r>g*1.4 and r>.4:return 'PaintedMetalYellow'
    if 'steel' in material.name.lower() and r>.2:return 'Chrome'
    if max(r,g,b)<.24:return 'PaintedMetalDarker'
    if b>r*1.7 or g<.45:return 'PaintedMetalGrey'
    return 'PaintedMetalColorable'

def export(file):
    bpy.ops.wm.open_mainfile(filepath=str(file))
    key=file.stem
    scene=bpy.context.scene
    scene.frame_set(1)
    folder=assets/key/'Geometry'
    folder.mkdir(exist_ok=True)
    metadata(folder)
    # The assembler supplies dimensions, origin and orientation for this family.
    guide=key.startswith('Guide')
    heavy=key.endswith('24')
    size=(.50 if heavy else .25) if guide else (.75 if heavy else .50)
    if key.endswith("80"):size=1 if guide else 1.5
    centre=0 if size in (.25,.75) else .125
    offset=.206 if guide else .25
    height=1.5 if key.endswith("80") else .75 if heavy else .5
    # FBX exports (x,z,-y). Connector50's rear conveyor sits at local
    # (.125,.125,+.375). Keep its 50 cm footprint centered for both cap sizes.
    def transform(v):
        if guide:return (centre+v.x,centre+v.y,v.z+offset-height/2)
        return (.125+v.x,v.z-.125,.125+v.y)
    boxes=[([centre,0,-centre],[size,height,size])] if guide else [
        ([.125,.125,.25],[size,size,.25]),([.125,.125,.125-(height-.25)/2],[size-.1,size-.1,height-.25])]
    if not guide:
        # Side runners bridge the recessed manifold to the mounting plane.
        for side in [-1,1]:
            bpy.ops.mesh.primitive_cube_add(size=1,location=(side*(size/2-.016),0,-.219))
            bpy.context.object.dimensions=(.032,size-.016,.062)
    # The inspection rigs show a sample line. Its center core would otherwise
    # remain sticking through empty guides and behind a moving live cable.
    objects=[o for o in scene.objects if o.type in ('MESH','CURVE','FONT') and not o.hide_render
             and not o.name.startswith(('Woven sleeve','Drum tracer')) and o.name.split('.')[0]!='Core']
    for ob in objects:
        if ob.type=='CURVE':
            ob.data.bevel_resolution=0
            ob.data.resolution_u=2
    bpy.context.view_layer.update()
    deps=bpy.context.evaluated_depsgraph_get()
    parts={}
    for ob in objects:
        group='Foot'
        if '--mounts-only' in sys.argv:
            parent=ob.parent
            while parent:
                if parent.name.startswith('Elevation'):group='Pitch';break
                if parent.name.startswith('Azimuth'):group='Yaw';break
                parent=parent.parent
            if key.startswith('Winch') and ob.name.split('.')[0] in ('Spool','Spool shoulder','Reel flange'):
                group='Rotor'
        vertices,faces,slots=parts.setdefault(group,([],[],[]))
        source=ob if ob.type=='MESH' else ob.evaluated_get(deps)
        geo=ob.data if ob.type=='MESH' else source.to_mesh()
        start=len(vertices)
        vertices.extend(transform(ob.matrix_world@v.co) for v in geo.vertices)
        mat=palette(ob.active_material)
        for tri in geo.loop_triangles:
            if tri.area>1e-14:
                faces.append(tuple(start+j for j in tri.vertices))
                slots.append(mat)
        if ob.type!='MESH':source.to_mesh_clear()
    if '--mounts-only' in sys.argv:
        # Export in the same block space as the complete, static placement model.
        # Only the complete model carries the placement collider.
        order=['Foot','Yaw','Pitch']+(['Rotor'] if key.startswith('Winch') else [])
        assert set(parts)==set(order),(key,parts.keys())
        ids=[]
        for group in order:
            label=key+group
            build(folder,label,*parts[group])
            ids.append('new("'+identity((folder/(label+'.model')).relative_to(assets).as_posix())+'")')
        block=json.loads((folder.parent/(key+'_Block.partialdef')).read_text())['$Value']['Manipulator']['Guid']
        mounts.append('        [new("'+block+'")] = ['+', '.join(ids)+'], // '+key)
    else:build(folder,key,*parts['Foot'],boxes)

def build(folder,key,vertices,faces,slots,boxes=None):
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mesh=bpy.data.meshes.new('Fracture_01')
    mesh.from_pydata(vertices,[],faces)
    mesh.update()
    obj=bpy.data.objects.new('Fracture_01',mesh)
    bpy.context.collection.objects.link(obj)
    used=sorted(set(slots))
    for name in used:mesh.materials.append(bpy.data.materials.new(name))
    uv=mesh.uv_layers.new(name='UVMap')
    for face,name in zip(mesh.polygons,slots):
        face.material_index=used.index(name)
        axis=max(range(3),key=lambda i:abs(face.normal[i]))
        for j in face.loop_indices:
            pos=mesh.vertices[mesh.loops[j].vertex_index].co
            uv.data[j].uv=(pos[(axis+1)%3],pos[(axis+2)%3])
    fbx=folder/(key+'.fbx')
    bpy.ops.export_scene.fbx(filepath=str(fbx),object_types={'MESH'},use_mesh_modifiers=False,bake_anim=False,
        axis_forward='-Z',axis_up='Y',apply_unit_scale=True,apply_scale_options='FBX_SCALE_UNITS',use_tspace=True)
    ref=metadata(fbx)
    collider=collision(folder/(key+'_collision.gltf'),boxes) if boxes else None
    zero=dict(X=0,Y=0,Z=0)
    model=folder/(key+'.model')
    write(model,{'$Bundles':{'System.Runtime':'1.0.0.0','VRage':'4.1.1.97'},'$Type':'VRage:Keen.VRage.ContentPipeline.Models.ModelAssetData','$Value':{
      'MaterialAssignments':[{'MaterialName':s,'MaterialReference':materials['PaintedMetalColorable' if key.startswith(('Parked','Loose','Attached')) and s=='PaintedMetalDarker' else s]} for s in used],
      'MaterialStateOverrides':[],'GeometryAssets':[{'AssetReference':ref,'UsedMaterials':used,
          'Transformations':{'Translation':zero,'Rotation':zero,'Scale':1}}],
      'SuggestedModelSize':None,'CollisionShapesAsset':{'AssetReference':collider,'GroupsByFracture':[]}}})
    print(key,metadata(model),len(faces),'triangles',len(boxes or []),'colliders')
import sys
sys.path.insert(0,str(root/'models'))
from hooks import fitting
mounts=[]
if '--hooks-only' not in sys.argv:
    for file in sorted((root/'models/blocks').glob('*/*.blend')):
        if '--industrial' not in sys.argv or file.stem.endswith('80'):export(file)
if '--mounts-only' in sys.argv:
    assert len(mounts)==9
    (root/'Plugin/Game/MountAssets.cs').write_text(
        '// Generated by models/export.py --mounts-only\nnamespace HaxTethers.Game;\n\ninternal static class MountAssets\n{\n'
        '    internal static readonly Dictionary<Guid,Guid[]> Models = new()\n    {\n'+'\n'.join(mounts)+'\n    };\n}\n',encoding='utf8')
    sys.exit(0)
ids=[]
for tip in ('Hook','Magnetic','Auger'):
    for diameter in (8,24,80):
        for mode in ('Parked','Loose','Attached'):
            folder=assets/f'Winch{diameter}'/'Geometry'
            key=f'{mode}{tip}{diameter}'
            build(folder,key,*fitting(diameter,mode,tip))
            uid=identity((folder/(key+'.model')).relative_to(assets).as_posix())
            ids.append(f'        new("{uid}"), // {key}')
(root/'Plugin/Game/TipAssets.cs').write_text(
    '// Generated by models/export.py\nnamespace HaxTethers.Game;\n\ninternal static class TipAssets\n{\n'
    '    internal static readonly Guid[] Models =\n    [\n'+'\n'.join(ids)+'\n    ];\n}\n',encoding='utf8')

