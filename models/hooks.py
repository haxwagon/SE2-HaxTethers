"""Build the visible end fittings as ordinary SE2 assets, including the parked leader."""
import math
from mathutils import Vector

def fitting(diameter, mode, tip):
    scale=2.68 if diameter==80 else 1.34 if diameter==24 else 1
    vertices,faces,slots=[],[],[]
    def pt(x,z,y=0):
        if diameter==80 and mode=="Parked" and z<0:z/=2
        return Vector((x,y,z))*scale
    def tube(a,b,r,t,mat,sides=12):
        axis=(b-a).normalized()
        u=axis.orthogonal().normalized()
        v=axis.cross(u)
        first=len(vertices)
        for center,radius in ((a,r),(b,t)):
            for j in range(sides):
                angle=math.tau*j/sides
                p=center+scale*radius*(math.cos(angle)*u+math.sin(angle)*v)
                if mode=='Parked':
                    # Local +Z along the cable maps to the drum's -Y outlet.
                    mouth=Vector({8:(.125,-.026,-.017),24:(.125,-.101,-.085),80:(.125,-.327,-.545)}[diameter])
                    p=mouth+Vector((p.x,-.15-p.z,p.y))
                vertices.append((p.x,-p.z,p.y))
        def face(*indices):
            faces.append(tuple(first+j for j in indices))
            slots.append(mat)
        for i in range(sides):
            j=(i+1)%sides
            face(i,j,i+sides)
            face(j,j+sides,i+sides)
        for i in range(1,sides-1):
            face(0,i+1,i)
            face(sides,sides+i,sides+i+1)
    dark,steel,gold='PaintedMetalDarker','Chrome','PaintedMetalYellow'
    def band(a,b,r,t,mat):
        tube(pt(0,a),pt(0,b),r,t,mat)
    start=-.145/(1.34 if diameter==80 else scale) if mode=='Parked' else -.145
    if mode=='Parked':
        radius=diameter*.0005/scale
        band(-.15/(1.34 if diameter==80 else scale),start+.001,radius,radius,gold)
    band(start,-.093,diameter*.00065/scale+.005,.021,dark)
    band(-.093,-.071,.024,.032,steel)
    band(-.071,-.030,.033,.033,gold)
    band(-.057,-.049,.034,.034,dark)
    band(-.030,-.012,.031,.023,steel)
    if tip=='Magnetic':
        band(-.012,.006,.023,.041,steel)
        band(.006,.018,.041,.049,gold)
        band(.018,.033,.049,.049,dark)
        band(.033,.039,.047,.047,steel)
        band(.039,.041,.032,.032,'EmissiveWhite' if mode=='Attached' else dark)
        for i in range(6):
            x,y=.042*math.cos(i*math.pi/3),.042*math.sin(i*math.pi/3)
            tube(pt(x,.014,y),pt(x,.031,y),.008,.008,gold,8)
    elif tip=='Auger':
        band(-.012,.013,.025,.025,dark)
        band(.013,.024,.026,.026,gold)
        band(.024,.141,.013,.013,steel)
        band(.141,.164,.013,.001,steel)
        # Five turns of solid helical flighting around the bit.
        first=len(vertices)
        for i in range(101):
            angle=i*math.tau/20
            for r,dz in ((.012,-.003),(.030,-.0015),(.030,.0015),(.012,.003)):
                p=pt(r*math.cos(angle),.030+.00107*i+dz,r*math.sin(angle))
                if mode=='Parked':
                    p=Vector({8:(.125,-.176,-.017),24:(.125,-.251,-.085),80:(.125,-.477,-.545)}[diameter])+Vector((p.x,-p.z,p.y))
                vertices.append((p.x,-p.z,p.y))
            if i:
                for side in range(4):
                    a=first+(i-1)*4+side
                    b=first+(i-1)*4+(side+1)%4
                    faces.extend(((a,b+4,b),(a,a+4,b+4)))
                    slots.extend((gold,gold))
        for base,order in ((first,[0,3,2,1]),(first+400,[0,1,2,3])):
            a,b,c,d=[base+j for j in order]
            faces.extend(((a,c,b),(a,d,c)))
            slots.extend((gold,gold))
    elif mode=='Attached':
        band(-.012,.006,.026,.026,'EmissiveWhite')
    else:
        jaw=[(0,-.016),(-.035,.004),(-.042,.055),(-.022,.083),(.017,.083),(.038,.060),(.038,.044)]
        for a,b in zip(jaw,jaw[1:]):
            tube(pt(*a),pt(*b),.014,.014,steel)
        tube(pt(0,-.016),pt(.038,.047),.009,.009,gold)
        tube(pt(0,-.009,-.023),pt(0,-.009,.023),.012,.012,dark)
    return vertices,faces,slots
