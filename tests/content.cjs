const fs=require("node:fs"),p=require("node:path"),assert=require("node:assert/strict")
const root=p.resolve(__dirname,"..")
const project="HaxTethers",area="Tethers",expected=9
const read=file=>JSON.parse(fs.readFileSync(file,"utf8").replace(/^\uFEFF/,"")).$Value
const folder=p.join(root,"Mod",project), assets=p.join(folder,"Assets")
const vrg=read(p.join(folder,project+".vrgproj"))
assert.equal(vrg.Type,"Mod")
assert.equal(vrg.Name,project)
assert.deepEqual(vrg.ProjectDependencies.map(x=>x.Guid),["56dacb76-e25e-468a-9432-21964a9a0569"])
assert.equal(read(assets+".meta").InternalItems[0].DefinitionSetName,"World")
const ids=new Set([vrg.ProjectID.Guid])
const blocks=fs.readdirSync(assets,{withFileTypes:true}).filter(x=>x.isDirectory())
assert.equal(blocks.length,expected)
const labels=JSON.parse(fs.readFileSync(p.join(assets,project+".loc-texts"),"utf8"))
const group=read(p.join(assets,"Winch8","Winch8_Group.def"))
assert(labels[group.Name])
for(const {name} of blocks){
 const blockdir=p.join(assets,name)
 function load(part){
   const file=p.join(blockdir,name+"_"+part+(["Group","Kind"].includes(part)?".def":".partialdef"))
   const doc=read(file)
   const value=doc.Manipulator??doc
   assert.equal(value.Guid,read(file+".meta").AssetID)
   assert(!ids.has(value.Guid));ids.add(value.Guid)
   if(doc.Manipulator){
     assert.equal(doc.PartialDefinitionKind,"Copy")
     assert.notEqual(doc.BaseDefinition,value.Guid)
   }
   return value
 }
 const kind=load("Kind"),def=load("Block"),bind=load("Binding")
 const model=load("Model"),geometry=p.join(blockdir,"Geometry",name)
 const targets=name.startsWith("Guide")?[]:[name.startsWith("Winch")?"HaxWinchGrab":"HaxTowAttach"]
 for(const target of targets){
   const d=model.Dummies
   assert.equal(new Set(d.Keys).size,d.Keys.length)
   const hits=d.Changed.filter(x=>x.Value.Name===target)
   assert.equal(hits.length,1,name+" "+target)
   assert.equal(hits[0].Kind,"Insert")
   assert(d.Keys[hits[0].Index])
   const zone=hits[0].Value
   assert(zone.Transform.Transform.Position.Z-zone.Scale.Z/2 < (name.endsWith("24")?-.375:-.125))
   assert.equal(hits[0].Value.Type,"b15d441f-88d0-4722-a377-7adfd75579e7")
 }
 const ref=file=>"{G}"+read(file+".meta").AssetID
 assert.equal(model.Model,ref(geometry+".model"))
 assert(model.BuildProgressModels.every(x=>x.Value.Model===model.Model))
 const source=read(geometry+".model")
 assert.equal(source.GeometryAssets[0].AssetReference,ref(geometry+".fbx"))
 assert(fs.statSync(geometry+".fbx").size>1024)
 assert.equal(source.CollisionShapesAsset.AssetReference,ref(geometry+"_collision.gltf"))
 const collision=JSON.parse(fs.readFileSync(geometry+"_collision.gltf","utf8"))
 assert.equal(collision.extensions.MSFT_collision_primitives.colliders.length,name.startsWith("Guide")?1:2)
 assert.equal(collision.buffers[0].uri,name+"_collision.bin")
 assert.equal(collision.buffers[0].byteLength,fs.statSync(geometry+"_collision.bin").size)
 assert.equal(def.BlockKind,kind.Guid)
 assert.equal(def.UIData.Name,kind.Name)
 assert(labels[def.UIData.Name] && labels[kind.Description])
 assert.equal(def.PlacerDefinition,read(p.join(assets,"SharedPlacement.partialdef")).Manipulator.Guid)
 const icon=p.join(blockdir,name+"_Icon.png")
 assert.equal(def.UIData.Icon,"{G}"+read(icon+".meta").AssetID)
 assert.equal(fs.readFileSync(icon).readUInt32BE(16),200)
 assert.equal(kind.BlockGroups[0].Value,group.Guid)
 assert.equal(group.Subcategories[0].Value,"60ccbebe-d1e2-4ff5-8c01-13b9c711a998")
 for(const side of ["Server","Client"]){
   const prefab=load(side),comp=load(side+"Composition")
   const changes=comp.Components.Changed
   assert.equal(prefab._entity.Definition,comp.Guid)
   assert(changes.some(change=>change.Value.Definition===def.Guid && comp.Components.Keys[change.Index]))
   assert(changes.some(change=>change.Value.Definition===model.Guid && comp.Components.Keys[change.Index]))
   if(side==="Server")assert.equal(bind.ServerComposite,comp.Guid)
   else assert.equal(bind.ClientPrefab,prefab.Guid)
 }
 for(const file of [p.join(root,"models/blocks",area,name+".blend"),p.join(root,"models/inspection",name+".hli")])assert(fs.statSync(file).size>1024)
 console.log("PASS",name,"menu, block, binding, models")
}
const catalog=fs.readFileSync(p.join(root,'Plugin/Game/TipAssets.cs'),'utf8')
const index=[...catalog.matchAll(/new\("([a-f0-9-]+)"\), \/\/ (\w+)/g)]
assert.equal(index.length,27)
let next=0
for(const tip of ["Hook","Magnetic","Auger"]) for(const size of [8,24,80]) for(const pose of ["Parked","Loose","Attached"]){
 const key=pose+tip+size, base=p.join(assets,"Winch"+size,"Geometry",key)
 const [,guid,name]=index[next++]
 assert.equal(name,key)
 assert.equal(read(base+".model.meta").AssetID,guid)
 assert.equal(read(base+".model").GeometryAssets[0].AssetReference,"{G}"+read(base+".fbx.meta").AssetID)
 assert(fs.statSync(base+".fbx").size>1024)
}
console.log("PASS 27 tip assets and renderer ordering")
const mounts=fs.readFileSync(p.join(root,"Plugin/Game/MountAssets.cs"),"utf8")
const parts=new Set()
for(const {name} of blocks){
 const dir=p.join(assets,name)
 const guid=read(p.join(dir,name+"_Block.partialdef")).Manipulator.Guid
 const row=mounts.split("\n").find(line=>line.includes(guid))
 assert(row,name)
 const ordered=Array.from(row.matchAll(/new\("([0-9a-f-]+)"\)/g),m=>m[1]).slice(1)
 const expected=["Foot","Yaw","Pitch"]
 if(name.startsWith("Winch"))expected.push("Rotor")
 assert.deepEqual(ordered,expected.map(part=>{
    const base=p.join(dir,"Geometry",name+part)
    const asset=read(base+".model.meta").AssetID
    const model=read(base+".model")
    assert(!parts.has(asset));parts.add(asset)
    assert.equal(model.GeometryAssets[0].AssetReference,"{G}"+read(base+".fbx.meta").AssetID)
    assert.equal(model.CollisionShapesAsset.AssetReference,null)
    assert(fs.statSync(base+".fbx").size>1024)
    return asset
 }))
}
assert.equal(parts.size,30)
console.log("PASS all 30 rigid mount assets match the nine placed block IDs")

