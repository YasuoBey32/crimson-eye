# Procedural three-dimensional spider rig. Each limb has its own world plant,
# swing interval and two-link knee solver. Camera points along -Z. Units are cm.
import bpy, sys, os, math, random
from math import cos, sin, pi, sqrt, exp, atan2
from mathutils import Vector as V
args=sys.argv[sys.argv.index('--')+1:] if '--' in sys.argv else []
bpy.ops.wm.read_factory_settings(use_empty=True)
sc=bpy.context.scene
sc.render.engine='CYCLES';sc.cycles.samples=int(os.getenv("SAMPLES","32"));sc.cycles.use_denoising=False
sc.cycles.max_bounces=2;sc.cycles.diffuse_bounces=1;sc.cycles.glossy_bounces=1
sc.cycles.use_adaptive_sampling=False
sc.cycles.seed=11
sc.render.film_transparent=True
sc.render.resolution_percentage=100
sc.render.resolution_x=sc.render.resolution_y=int(os.getenv('RES','816'))
sc.render.image_settings.file_format='PNG';sc.render.image_settings.color_mode='RGBA'
sc.view_settings.view_transform='Standard'
sc.world=bpy.data.worlds.new("Dark studio");sc.world.color=(.085,.037,.04)
def place(obj): sc.collection.objects.link(obj);return obj
camera=bpy.data.cameras.new("Macro")
camera.type='ORTHO';camera.ortho_scale=11.15
sc.camera=place(bpy.data.objects.new("Lens",camera));sc.camera.location=(0,0,15)
def area(loc,size,color,power,width=None):
 a=bpy.data.lights.new('softbox',type='AREA');a.energy=power;a.color=color
 a.shape='DISK' if width==None else 'RECTANGLE';a.size=size
 if width!=None:a.size_y=width
 o=place(bpy.data.objects.new('softbox',a));o.location=loc
 o.rotation_euler=(-V(loc)).to_track_quat('-Z','Y').to_euler()
area((1,4.3,6.4),7,(.96,.83,.87),530,.84)
area((-3.6,-4,3.5),7.4,(1,.023,.011),476,2.2)
area((3,-.5,5),4,(1,.1,.085),116)
area((-3,3,1.9),4,(1,.065,.043),312)
area((0,-1,-6),10,(1,.095,.031),880)
area((-2,-4,5),7,(.72,.69,.88),201,.44)
mats=[]
def mat(name,base,rough,metal=.15,pattern=0,emit=0):
 m=bpy.data.materials.new(name);m.use_nodes=True
 tree=m.node_tree;n=tree.nodes;b=n.get("Principled BSDF");l=tree.links.new
 def rgb(b):return (*b,1)
 b.inputs['Base Color'].default_value=rgb(base);b.inputs['Roughness'].default_value=rough
 b.inputs['Metallic'].default_value=metal
 if pattern:
  c=n.new('ShaderNodeTexCoord')
  tex=n.new('ShaderNodeTexNoise');tex.inputs["Scale"].default_value=pattern;tex.inputs['Detail'].default_value=4
  l(c.outputs['Object'],tex.inputs['Vector'])
  r=n.new("ShaderNodeValToRGB");r.color_ramp.elements[0].position=.3;r.color_ramp.elements[0].color=rgb([v*.22 for v in base])
  r.color_ramp.elements[1].position=.68;r.color_ramp.elements[1].color=rgb([v*1.38 for v in base])
  l(tex.outputs['Fac'],r.inputs['Fac']);l(r.outputs['Color'],b.inputs['Base Color'])
  bump=n.new('ShaderNodeBump');bump.inputs['Strength'].default_value=.22;bump.inputs['Distance'].default_value=.016
  l(tex.outputs['Fac'],bump.inputs['Height']);l(bump.outputs['Normal'],b.inputs['Normal'])
 if emit:
  b.inputs['Emission Color'].default_value=rgb((1,.016,.002))
  b.inputs['Emission Strength'].default_value=emit
 mats.append(m);return len(mats)-1
JET=mat("Polished obsidian",(.0051,.0012,.002),.26,.34)
RUBY=mat("Venous shell",(.125,.0029,.0018),.32,.14,18)
AMBER=mat("Lacquer",(.255,.007,.001),.33,.12,31,.16)
CAR=mat('Ribbed carapace',(.021,.0017,.0027),.315,.11,26)
SAT=mat('Velvet',(.017,.001,.0019),.40,.08,38)
PEL=mat('Hair',(.026,.002,.003),.57,.09)
RUS=mat("Bristles",(.16,.021,.002),.46,.16)
VEIN=mat("Scarlet",(.24,.006,.004),.32,.11,25,.60)
COR=mat("Eye",(.12,.001,.001),.09,.5,0,1.64)
HOT=mat("Catchlight",(.9,.18,.07),.16,.15,0,3.5)
LEG=mat('Tibia',(.055,.001,.0015),.29,.22,26,.059)
UP=V((0,0,1));Y=V((0,1,0));X=V((1,0,0))
verts=[];faces=[];indexes=[]
def face(mi,vs):faces.append(vs);indexes.append(mi)
def ov(p,r,mi,N=16,M=9,tilt=0,pear=0):
 p=V(p);rx,ry,rz=r
 first=len(verts)
 for j in range(M+1):
  a=pi*(j/M-.5);f=max(.002,cos(a))
  for k in range(N):
   b=2*pi*k/N;u=f*cos(b)
   v=f*sin(b)*ry*(1-pear*u);d=u*rx
   verts.append((p.x+d*cos(tilt)-v*sin(tilt),p.y+v*cos(tilt)+d*sin(tilt),p.z+rz*sin(a)*(1-pear*u)))
   if j:
    i=first+j*N+k;ii=first+j*N+(k+1)%N
    face(mi,(i-N,ii-N,ii,i))
def tube(points,radii,mi,n=9):
 start=len(verts);u=None
 for j in range(len(points)):
  t=(points[min(len(points)-1,j+1)]-points[max(j-1,0)]).normalized()
  u=(t.cross(UP if abs(t.z)<.97 else X) if u==None else u-u.dot(t)*t).normalized()
  v=t.cross(u)
  for k in range(n):
   a=k*2*pi/n
   verts.append(points[j]+(u*cos(a)+v*sin(a))*radii[j])
   if j:
    i=start+j*n+k;ii=start+j*n+(k+1)%n
    face(mi if type(mi)==int else mi[j-1],(i-n,ii-n,ii,i))
def hair(a,b,c,r,mi):
 start=len(verts)
 h=b-a;u=h.cross(UP if abs(h.normalized().z)<.97 else X).normalized()*r;v=h.normalized().cross(u)
 verts.extend([a+u,a-u*.5+v*.866,a-u*.5-v*.866,b+.49*u,b-.245*u+.425*v,b-.245*u-.425*v,c])
 for k in range(3):
  i=start+k;j=start+(k+1)%3;face(mi,(i,j,j+3,i+3));face(mi,(i+3,j+3,start+6))
def limb(a,b,r,r1,kind,mi,hairs,bend=0):
 d=b-a;axis=d.normalized();u=axis.cross(UP).normalized();v=axis.cross(u).normalized()
 steps=[0,.029,.073,.12,.20,.52,.75,.88,.94,.98,1]
 rr=[.71,1.06,1.1,1.02,.97,.91,.92,.94,1.07,1,.79]
 bands=[JET,mi,mi,RUBY if kind%3 else JET,mi,mi,mi,LEG,AMBER if kind!=2 else RUBY,CAR]
 tube([a+t*d+bend*sin(t*pi)*v for t in steps],[(r+(r1-r)*t)*f for t,f in zip(steps,rr)],bands,12)
 for i in range(hairs):
  t=rng.random();angle=rng.random()*2*pi
  z=cos(angle)*u+sin(angle)*v
  p=a+t*d+(r*(1-t)+r1*t)*.87*z+v*bend*sin(t*pi)
  scale=(.034+.104*rng.random()**1.7)*(1.95 if i%11==3 else 1)
  y=p+scale*(axis*(.11+.8*rng.random())+z*(.4+.55*rng.random()))
  hair(p,p.lerp(y,.48)-axis*.12*scale,y,.004+rng.random()*.0045,PEL if i%8 else RUS)
def shell(p,r,kind,m):
 rx,ry,rz=r
 ov(p,r,m,48,26,pear=.12 if kind else -.09)
 for j in range(920 if kind else 620):
  theta=rng.uniform(0,2*pi);z=rng.uniform(-.93,1);c=sqrt(1-z*z)
  q=V((c*cos(theta),c*sin(theta),z))
  b=p+V((rx*q.x,ry*q.y*(1-q.x*(.12 if kind else -.09)),rz*q.z*(1-q.x*(.12 if kind else -.09))))*.984
  l=rng.uniform(.024,.091)*(1 if kind else .85)
  y=b+l*(q*.88-X*.73)
  hair(b,b.lerp(y,.5)+X*(.14*l),y,.003+rng.random()*.004,PEL if j%11 else RUS)
def spider(model,n):
 global rng
 rng=random.Random(480+model)
 attack=n>=24
 reach=(n-23)/8 if attack else 0
 t=(.24+reach*.11 if attack else n/24);p=t*2*pi
 strength=[1,.84,.92][model]
 sway=.048*sin(p)
 z=.795+.025*cos(p*2+.27)+.47*reach
 ceph=V((.19,sway,z+.43*reach));abd=V(([-.935,-.937,-.81][model],sway*1.5-.037*sin(p+.2),z+.112+.03*cos(p*2)-.105*reach))
 rx,ry,rz=[(.793,.537,.536),(.865,.397,.414),(.651,.559,.556)][model]
 shell(abd,(rx,ry,rz),1,[SAT,RUBY,CAR][model])
 def skin(u,v,depth=0):
  return abd+V((u*rx,v*ry*(1-.12*u),rz*(1-.12*u)*sqrt(max(.001,1-u*u-v*v))+depth))
 # Irregular paired abdominal markings, reddish heart mark and thin transverse veins.
 for side in [-1,1]:
  for j in range(5):
   a=.47-.248*j;b=.18+.16*sin(j*pi/5)
   for k in range(2):
    pts=[];rads=[]
    for l in range(12):
     f=l/11;u=a-(.24 if model!=2 else -.094)*f+.02*cos(7*f+j)-k*.052
     v=side*((.034 if model!=2 else .153)+f*(b+.16)+.019*sin(8*f+j*3))
     pts.append(skin(u,v,-.001));rads.append((.006+.034*sin(f*pi)**.8)*(.58 if k else 1))
    tube(pts,rads,(CAR if model==1 else (VEIN if (j+model)%2==0 else RUBY)) if k==0 else LEG,7)
   ov(skin(a-.025,side*.495),(.056,.041,.024),JET if model!=2 else AMBER,9,6)
  pts=[skin(.65-j*.078,side*(.62+.085*sin(j*.44)-.002*j),.002) for j in range(17)]
  tube(pts,[.014+.007*sin(pi*j/16) for j in range(17)],RUBY if model!=1 else JET,6)
  ov(abd+V((-rx*.945,side*.074,-.063)),(.106,.06,.078),JET)
 tube([skin(.79-j*.065,.035*sin(j*1.1),.001) for j in range(25)],[.007+.043*(.55+.45*cos(.68*j))*sin(j*pi/24) for j in range(25)],VEIN if model!=1 else JET,8)
 ov(ceph-X*.5,(.38,.214,.207),JET)
 shell(ceph,(.56,.439,.335),0,[CAR,SAT,RUBY][model])
 for side in [-1,1]:
  for j in range(4):
   a=.72+j*.487
   pts=[]
   for l in range(11):
    f=.15+l*.078
    pts.append(ceph+V((.562*f*cos(a+.29*(1-f)),.432*side*f*sin(a+.29*(1-f)),.336*sqrt(1-f*f)+.005)))
   tube(pts,[.013+.028*sin(pi*l/10) for l in range(11)],RUBY if model==0 else JET,8)
  # Chelicerae, folded hooks and articulated pedipalps
  ov(ceph+V((.55,side*(.132+.033*reach),-.07+.13*reach)),(.234,.128,.18),CAR,19,11,side*.28)
  hook=[ceph+V((.71+.164*sin(f*pi*.82)+.11*reach*f,side*(.17-.142*f*f),-.023-.13*f+.24*reach)) for f in [i/9 for i in range(10)]]
  tube(hook,[.056*(1-k/9)**.72+.003 for k in range(10)],JET,10)
  paw=ceph+V((.293,side*.24,-.073))
  for k,g in enumerate([(.51,.411,.028),(.77,.36,.064),(.905,.286+.045*sin(p*2+side)+.26*reach,-.021+.6*reach)]):
   nxt=ceph+V((g[0],side*g[1],g[2]+.058*sin(p+.58*side+k)))
   limb(paw,nxt,.053,.048,k,LEG,25);ov(nxt,(.063,.051,.055),JET,10,7);paw=nxt
  for x,y,rad in [(.429,.074,.062),(.388,.211,.043),(.304,.287,.039),(.284,.146,.034)]:
   a=ceph+V((x,y*side,.334*sqrt(max(.01,1-(x/.56)**2-(y/.446)**2))+.016))
   ov(a,(rad*1.25,rad*1.25,rad),JET);ov(a+UP*rad*.6,(rad*.80,rad*.80,rad*.78),COR)
   ov(a+UP*rad*1.28+Y*rad*.21-X*rad*.12,(rad*.28,rad*.28,rad*.20),HOT,9,6)
 # planted coordinates, knee pose and tip proportions
 params=[(.446,.284,1.83,2.38,2.09,3.52,1.69,4.41,1.05),
         (.225,.36,.56,2.58,1.86,1.81,3.72,2.18,4.47),
         (-.088,.34,-.615,2.12,1.73,-1.7,3.18,-2.16,3.99),
         (-.239,.235,-1.78,2.09,2.08,-3.42,1.73,-4.27,1.24)]
 for side in [-1,1]:
  for k,(bx,by,kx,ky,kz,ax,ay,tx,ty) in enumerate(params):
   w=[.081,.077,.072,.085][k]*strength
   # Each specimen has a different reach, knee height and stance.
   if model==1:
    if k==0: ky-=.56; kx+=.43; ay-=.08; ty-=.31
    if k==1: kx+=.45; ax+=.63; tx+=.83; ty-=.6
    if k==2: kx+=.39; ax+=.59; tx+=.82
    if k==3: kx+=.23; ky+=.47; ty+=.64
   if model==2:
    if k==0: ky+=.13; kx-=.15; ay+=.27; ty+=.67;tx-=.28
    if k==1: kx-=.51; ax-=.54; tx-=.7;ty-=.23
    if k==2: kx-=.33; ky+=.17; tx-=.35; ty-=.38
    if k==3: kx-=.47; ky-=.46; ay-=.46;ty-=.62
   ty+=.14*sin(side*3.7+1.2*k+model*1.7)
   start=V((bx,side*by,z-.084));base=V((bx+.12*(1.55-k),side*(by+.274),z+.02))
   spread=(.09+.07*model)*sin(k*4.53+model*3+side)
   a=V((ax+spread,side*ay,.283));toe=V((tx+spread,side*(ty+.21*cos(k+side*2+model)),.043))
   knee=V((kx+.18*sin(k*1.9+side*2.8),side*(ky+spread),kz))
   # Solve the knee on its admissible circle; preserve the leg's individual swivel.
   upper=(knee-base).length;lower=(knee-a).length
   phase=(t+.5*((k+(1 if side>0 else 0))%2)+[.04,.06,-.055,.008][k]+.019*side+.065*model)%1
   stance=.575
   f=max(0,(phase-stance)/(1-stance));lift=sin(f*pi)**1.35
   stride=1.27
   dx=stride*(.5-phase/stance if phase<=stance else -.5+f*f*(3-2*f))
   delta=V((dx,side*(.16*lift-sway),.55*lift))
   a+=delta;toe+=delta+V((.11*lift,.012*side,.12*lift))
   base.y+=sway;start.y+=sway
   if attack:
    # Lift and separate the leading pairs, fold the rear tarsi.
    raiseBy=[2.85,1.76,.45,.29][k]*reach
    base.z+=reach*(.28-.14*k);start.z+=reach*(.31-.14*k)
    a.z+=raiseBy;toe.z+=raiseBy*1.34
    a.x+=reach*[-.42,.56,.28,.45][k];toe.x+=reach*[-1.36,.72,.38,.79][k]
    a.y-=reach*side*[.47,.77,.37,.28][k];toe.y-=reach*side*[.48,1.17,.86,.05][k]
    knee.y+=reach*side*.29;knee.z+=raiseBy*.21
   line=a-base;d=line.length;axis=line.normalized()
   h=(upper**2-lower**2+d*d)/(2*d)
   lateral=(knee-base)-(knee-base).dot(axis)*axis
   joint=base+h*axis+sqrt(max(.01,upper*upper-h*h))*lateral.normalized()
   if attack and k<2:joint=joint.lerp(knee,reach*.31)
   pat=joint.lerp(a,.094)+UP*.067
   ankle=a.lerp(pat,.433)+UP*.067+Y*side*.105
   limb(start,base,w*1.22,w*.94,k,CAR,19)
   ov(base,(w*1.08,w,w),RUBY,12,7)
   limb(base,joint,w,w*.845,k,LEG if model!=1 else RUBY,86,.016)
   ov(joint,(w*.956,w*.965,w),JET,14,8)
   limb(joint,pat,w*.862,w*.79,k,AMBER if k%3!=1 else RUBY,24)
   limb(pat,ankle,w*.772,w*.654,k,CAR if model!=1 else LEG,64,-.038)
   ov(ankle,(w*.78,)*3,LEG,12,7)
   limb(ankle,a,w*.56,w*.41,k,LEG,57,.025)
   ov(a,(w*.48,)*3,JET,10,6)
   limb(a,toe,w*.385,w*.235,k,LEG,27,.019)
   hook=(toe-a).normalized()
   tube([toe,toe+.052*hook-UP*.017,toe+.079*hook-UP*.04],[.019,.014,.002],JET,7)
def render(model,n):
 verts.clear();faces.clear();indexes.clear()
 spider(model,n)
 if n>=24:
  from mathutils import Matrix
  lean=(n-23)/8
  transform=Matrix.Rotation(-.42*lean,3,'Y')@Matrix.Rotation(.065*sin(lean*pi),3,'X')
  for i,v in enumerate(verts):verts[i]=transform@(V(v)-V((0,0,1.3)))
 mesh=bpy.data.meshes.new('specimen')
 mesh.from_pydata(verts,[],faces)
 for mat in mats:mesh.materials.append(mat)
 mesh.polygons.foreach_set("material_index",indexes)
 mesh.polygons.foreach_set("use_smooth",[True]*len(faces))
 mesh.update()
 obj=place(bpy.data.objects.new('Araneae',mesh))
 sc.render.filepath=os.path.abspath('renders/w%d_%02d.png'%(model,n))
 bpy.ops.render.render(write_still=True)
 bpy.data.objects.remove(obj,do_unlink=True);bpy.data.meshes.remove(mesh)
for i in ([int(j) for j in args] if args else range(96)):
 render(i//32,i%32)
