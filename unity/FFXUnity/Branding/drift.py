"""B450 • hand-laid currents of light. Each cubic chain runs from wake to travelling spark.
The ribbons are cross sections through a twisting veil; shoulder ridges catch light edge-on.
All coordinates and colour stops are authored here. No textures or image inputs.
"""
import numpy as np
from scene import resample, normals, smoothstep, ramp, avoid_factor, Light, SS, N
from math import pi

C = (.07,.90,1); T = (.19,1,.81); B = (.12,.37,1); V = (.59,.27,1)
R = (1,.21,.61); P = (1,.49,.61); G = (1,.73,.29); IV = (1,.89,.67); ICE = (.56,1,1)
PAINT = [
    [V, B, C, T, ICE], [C, V, R, P, IV], [R, G, IV, T, C], [B, C, V, R, ICE],
    [T, B, C, ICE, C], [V, R, V, B, C], [R, P, G, IV, ICE], [V, B, T, C, ICE],
]
PALETTE_FOLD = np.asarray([C,V,G,C,T,R,IV,B])
# Per strand: palette, weight, breadth, head radius, chain of cubic control points.
# The last pair in each group of six positions is a knot. The others govern the tangent.
CURRENT = {
 'billow': [
 (4,1.04,1.55,7.5, [927,137, 670,298,605,80,423,204, 254,319,167,247,154,431]),
 (1,1.0,1.42,5.4, [722,1, 587,30,691,334,373,227, 246,184,130,387,217,500]),
 (6,.85,.75,4, [887,64, 688,268,637,88,486,192, 339,293,357,140,225,265]),
 (0,.97,1.3,5.8, [826,32, 695,272,487,240,377,208, 233,166,113,209,113,327]),
 (3,.68,1.15,0, [900,290, 688,71,493,100,373,239, 224,412,148,202,188,484]),
 (5,.55,1.13,4, [813,68, 710,245,659,251,529,211, 439,183,355,277,392,302]),
 (7,.5,.7,0, [954,87, 749,420,546,57,400,169, 138,399,169,267,68,500]),
 ]}


def curve(coords):
    knots = np.array(coords, float).reshape(-1,2)
    assert len(knots)%3 == 1
    t = np.linspace(0,1,361)[:,None]
    pts = []
    for i in range(0,len(knots)-1,3):
        a,b,c,d = knots[i:i+4]
        pts.append((1-t)**3*a + 3*t*(1-t)**2*b + 3*t*t*(1-t)*c + t**3*d)
    return resample(np.vstack(pts), .36)


def bottom(path, index):
    # Related, not mirrored: the swell runs deeper, rolls later, and changes its angle into the turn.
    x,y = path.T
    u = np.linspace(0,1,len(path))
    return np.c_[1024-x + 18*np.sin(y/87+index)*np.sin(pi*u) + 10*np.sin(index*2.7),
                 1024-y + 19*np.sin(x/94+index*.8)*np.sin(pi*u) + 12*np.cos(index*2.3)]


def strand(l, path, ink, weight, breadth, head, rng, style, solo=False):
    p = resample(path,.37)
    n = normals(p)
    # A folded wake can turn more tightly than its breadth. Smooth its normal over
    # a few pixels so the wisps continue to flow around the bend instead of spiking.
    if solo:
        f = np.hanning(55); f /= f.sum()
        n = np.stack([np.convolve(np.pad(q,27,mode='edge'),f,'valid') for q in n.T],axis=1)
        # A moving normal alone pinches the inside of bends into cusps.
        # Carry most of the transverse section along the overall bearing.
        dx,dy = p[-1]-p[0]
        n = .29*n + .71*np.array([-dy,dx])/np.hypot(dx,dy)
    u = np.linspace(0,1,len(p))
    life = smoothstep(0,.23 if solo else .31,u)
    lift = (.5+.50*u**.79) * life
    if not head:
        lift *= smoothstep(1,.65,u)
    # Do not repeat crossings at fixed intervals. The twist slows in shallow water.
    ph = rng.uniform(-pi,pi)
    angle = (ph + rng.uniform(1.25,2.1)*pi*2*u + .67*np.sin(7.8*u+ph)
             + .32*np.cos(13.7*u+ph*2))
    if solo:
        # Let the fold follow the entire flight rather than flicking back around the head.
        turns = {'wisp':1.09, 'tide':.73, 'glide':.42}[style]
        angle = ph + 2*pi*turns*u + .23*np.sin(5*u+ph)
    radius = (8.4 if solo else (28 if style=='billow' else 23)) * breadth
    fade = (.48+.52*np.sin(pi*u)**.75) * smoothstep(1, .72 if solo else .86, u)**.64
    fan = radius * fade
    colours = ramp(u, list(zip([0,.28,.55,.82,1], PAINT[ink])))
    col = colours * (weight * lift)[:,None]
    # A translucent folded film, with a narrow caustic that travels from one edge to the other.
    # Laying many filaments ACROSS its profile gives soft shoulders and a ridged cut edge.
    count = 22 if solo else 37
    cloth = (1.0 if solo else (1.58 if style=='billow' else 1.24))
    broad = .39+.46*np.sin(angle*.72 + ph)**2
    for j in range(count):
        v = 2*(j+.5)/count-1
        off = fan * (v*broad + .17*np.sin(angle+v*1.8) + .15*np.cos(angle*1.32+v*2.9))
        off += fade*(.08 if solo else 1.08)*np.sin(28*u+ph+v*3.8)
        xy = p + n*off[:,None]
        ridge = np.exp(-((v-.64*np.cos(angle*.82))/.22)**2)
        profile = (.39*(1-v*v)**.7 + .47*ridge + .11) * (.68+.32*np.sin(angle+v*1.2)**2)
        profile *= .61+.39*fade
        s = .37*SS**2 * (4.8 if solo else 10.6)*cloth/count
        l.add('smoke', *xy.T, col*(profile*s*rng.uniform(.68,1.3))[:,None])
    # A more opaque ridged fold. Its off-centre edge lights up independently
    # from the belly of the fabric, then fans open into the mist at the back.
    for j in range(12):
        v = j/11
        off = fan * (.58*np.cos(angle*.8+ph) + (.09+.27*np.sin(angle*.62)**2)*v)
        xy = p + n*off[:,None]
        power = (.42+.58*np.cos(angle*.43)**2) * (.72 if solo else 1.7) * (.23+.77*v)
        sheen = .48*col + .52*PALETTE_FOLD[ink]*lift[:,None]*weight
        l.add('lines', *xy.T, sheen*(.37*SS**2*power/12)[:,None])
    # A silkier, broader ridge with the same tangent, sweeping past the sharp strand.
    # Break the highlight as it twists away. The long wakes carry the brighter ridge.
    cut = (.52+.48*np.sin(angle*.77+ph+.6))**1.6
    for j in range(14):
        v = (j+.5)/14
        off = fan * (.25*np.cos(angle+ph) - .24*np.sin(angle*.6) + (.11+.28*cut)*v)
        xy = p + n*off[:,None]
        power = (.14+.86*cut) * (2.1 if solo else 4.25) * (1-.64*v)
        sheen = .71*col + .29*PALETTE_FOLD[ink]*lift[:,None]*weight
        l.add('lines', *xy.T, sheen*(.37*SS**2*power/14)[:,None])
    # A bright keel, a penumbra, and separate roaming filaments.
    for j in range(5 if solo else 8):
        ph2 = rng.uniform(0,2*pi)
        if j==0:
            k = .21*np.cos(angle*.76) + .13*np.sin(angle*1.8+ph)
            power = 1.83 if solo else 2.47
        else:
            k = rng.uniform(.55,1.68)*np.sin(angle*rng.uniform(.57,1.14)+ph2)
            k += rng.uniform(.12,.47)*np.sin(angle*1.42 + ph2*.57)
            power = (.94 if j<3 else .43)*rng.uniform(.7,1.18)
        xy = p + n * (fan*k)[:,None]
        depth = .22+.78*(.5+.5*np.cos(angle*.87+ph2))**.58
        if j == 0:
            depth = .54+.46*depth
        if j>2:
            depth *= smoothstep(rng.uniform(0,.35),.56,u)*smoothstep(rng.uniform(.8,1.03),.69,u)
        light = col if j<2 else .43*col + .57*np.roll(col, rng.integers(-len(p)//5,len(p)//5), axis=0)*lift[:,None]
        if j == 0:
            light = light*.79 + np.max(light,axis=1)[:,None]*.21
        l.add('lines', *xy.T, light*(.37*SS**2*depth*power)[:,None])
    if solo:
        # One lighter, longer hair drifts away on its own arc. It has no tight turns.
        tail = path[0]; lead = path[-1]; tangent = lead - path[int(len(path)*.84)]
        span = np.linalg.norm(lead-tail)
        normal = np.array([lead[1]-tail[1],tail[0]-lead[0]])/span
        curl = (1 if ink in (1,3,4) else -1)*span*.32
        alt = curve(np.array([tail, .6*tail+.4*lead+normal*curl,lead-2.05*tangent-normal*curl*.35,lead]).ravel())
        # The outer hair trails off the same shoulder, separating like a frayed edge.
        u2 = np.linspace(0,1,len(alt))
        guide = np.stack([np.interp(u2,u,q) for q in p.T],axis=1)
        alt = guide + (alt-guide)*{'wisp':.63,'tide':.45,'glide':.32}[style]
        shade = ramp(u2,[(0,V),(.46,PALETTE_FOLD[ink]),(.9,C),(1,ICE)])
        l.add('lines', *alt.T, shade*(.36*SS**2*.98*smoothstep(.09,.77,u2))[:,None])
    # Veils of coloured mist disintegrate into fine, hot spindrift.
    for blur, scale, amount, amp in [('smoke',.85,2.4,.57),('lines',.39,.86,.97),('lines',1.48,.054,13.0)]:
        ix = rng.integers(0,len(p),int(len(p)*amount))
        disperse = (np.sin(angle[ix]*.67) + rng.normal(0,scale,len(ix)))*fan[ix]
        xy = p[ix]+n[ix]*disperse[:,None]+rng.standard_normal((len(ix),2))*1.9
        emission = col[ix]*rng.exponential(amp,len(ix))[:,None]
        l.add(blur,*xy.T,emission)
    if not solo:
        # A few larger embers between the tiny specks. Cluster at the turns.
        for _ in range(6):
            k = rng.integers(len(p)//5, int(len(p)*.89))
            x,y = p[k]+n[k]*rng.normal(0,35)
            r = rng.uniform(.43,1.28)
            l.heads.append(((x,y),r,PALETTE_FOLD[ink]))
    if head:
        l.heads.append((p[-1],head,PAINT[ink][-1]))


# Eight independent bearings. Keep R7's heads, lengths and palette.
FREE = [ # head, vector back into wake, bend, phase, colour, head radius
  ((257,102),(-151,92), -1,.71,3,5.4), ((874,282),(-149,-55),-1,2.4,5,4.7),
  ((556,321),(-116,-21),1,4.4,2,3.45), ((108,670),(93,91),-1,3.25,0,4.3),
  ((733,910),(143,-89),1,1.4,1,5.65), ((940,409),(-55,-96),1,5.3,4,4.1),
  ((344,717),(-95,36),1,5.65,5,3.65), ((599,939),(-99,-20),1,.12,2,3.6),
 ]


def flight(head, back, sign, phase, style, i):
    a = np.array(back, float); d = np.linalg.norm(a); a/=d
    b = sign*np.array([-a[1],a[0]])
    t = np.linspace(0,1,750)
    # Project a swept ribbon onto the flight axis. Roll out the short R7 coil
    # on a long pitch; never stop or reverse the axial travel in Tide or Glide.
    turn = [.52,.41,.59,.64,.32,.57,.38,.5][i]
    tilt = [.022,.153,-.056,.006,.222,-.023,.164,.029][i]
    az = [0,-1.2,.29,1.26,-1.8,-.9,.83,1.2][i]
    envelope = np.sin(pi*t)
    bow = envelope*(.115+.102*np.sin(phase))
    slip = (.1*np.sin(phase+5.7*t)-.08)*t
    if style=='wisp':
        pitch = .5+.5*np.tanh((t-turn)*2.85)
        angle = 2*pi*(.53*(pitch-.5) + .65*(t-turn)) + az
        along = tilt*.53
        depth = .09
    elif style=='tide':
        angle = 2*pi*(.89+.07*np.cos(phase))*(t-.5) + az*.78 + .3*np.sin(phase)
        along = tilt*.34
        depth = .109
    else:
        angle = pi*(1.08*t-.47) + .76*az
        along = tilt*.13
        depth = .083
    drift = envelope*np.sin(angle)
    forward = t - along*drift
    side = bow + depth*envelope*np.cos(angle) + slip
    side += (.34 if i in (0,2,6) else -.26)*along*drift
    path = np.asarray(head) + d*1.14*(a*forward[:,None] + b*side[:,None])
    return path[::-1], 1.92 * min(1,d/160)


def headlight(buf, centre, radius, hue):
    # A small incandescent pearl and a refracted halo, not a star with a long lens flare.
    x,y = centre
    x0,x1 = max(0,int(x-95)), min(1024,int(x+96))
    y0,y1 = max(0,int(y-95)), min(1024,int(y+96))
    X,Y = np.meshgrid((np.arange(x0,x1)+.5-x)/radius,(np.arange(y0,y1)+.5-y)/radius)
    r = np.hypot(X,Y)
    tint = np.array(hue)*.83 + np.array(C)*.17
    pearl = 2.1*np.exp(-r**2/1.36) + 1.35*smoothstep(1.06,.63,r)
    halo = .72*np.exp(-r**2/4.8) + .37*np.exp(-r*r/16) + .129*np.exp(-r*r/61)
    ring = .062*np.exp(-((r-3.3)/.29)**2) * (.54+.46*np.sin(np.arctan2(Y,X)+1.4))
    ray = .26*(np.exp(-abs(Y)*5.8-abs(X)*.38)+np.exp(-abs(X)*6.6-abs(Y)*.57))
    buf[y0:y1,x0:x1] += pearl[...,None]*(.66*tint+.34) + (halo+ring+ray)[...,None]*tint


def gaussian(buf, sx, sy=None):
    sy = sx if sy is None else sy
    fy = np.fft.fftfreq(1024).astype(np.float32)[:,None]
    fx = np.fft.rfftfreq(1024).astype(np.float32)[None,:]
    g = np.exp(-2*pi*pi*((sx*fx)**2+(sy*fy)**2))
    return np.stack([np.fft.irfft2(np.fft.rfft2(ch)*g) for ch in buf.transpose(2,0,1)],axis=-1)


def draw(style, free=False):
    l = Light(); l.heads=[]
    if free:
        for i,(head,back,sign,phase,ink,r) in enumerate(FREE):
            path, width = flight(head,back,sign,phase,style,i)
            if style in SPINS:
                spin(l,path,ink,width,r,phase,style,np.random.default_rng(7117+i))
            else:
                strand(l,path,ink,.97,width,r,np.random.default_rng(7117+i),style,True)
    else:
        for side in (0,1):
            for i,(ink,w,breadth,r,pts) in enumerate(CURRENT[style]):
                path = curve(pts)
                if side:
                    path = bottom(path,i)
                    ink = [7,3,6,1,0,5,2,4][ink]
                strand(l,path,ink,w,breadth,r,np.random.default_rng(4119+i+side*10),style)
    def resolve(kind):
        v = l.buffer(kind)
        return v.reshape(1024,SS,1024,SS,3).mean(axis=(1,3))
    L = resolve('lines'); K = resolve('smoke')
    glow = (.81*gaussian(L,.45) + .49*gaussian(L,1.48) + .38*gaussian(K,.6)+ .49*gaussian(K,1.6)
            + .46*gaussian(K,4) + .33*gaussian(L+K,10) + .32*gaussian(L+K,25))
    # Tiny etched flecks, avoiding the flat digital look of perfectly smooth splines.
    rng = np.random.default_rng(34468)
    glow *= (1 + np.clip(.062*rng.standard_normal((1024,1024,1)), -.21, .21))
    for h in l.heads:
        headlight(glow,*h)
    return np.maximum(glow,0).astype(np.float32)

# Orbit radius, turns, angular position at mid-flight, spectral tint, light flux.
SPINS = {
    "silk": [(7,.81,0,ICE,1.95),(12,1.04,.34,V,1.38),(10,.68,.69,R,1.02)],
    "prism": [(13,.77,0,C,1.52),(9,1.14,.23,V,1.26),(17,.94,.51,R,1.1),(12,.59,.76,G,.87)],
    "fan": [(18,.62,0,T,1.08),(12,1.18,.2,B,.99),(21,.87,.4,V,.91),(10,.74,.6,R,.84),(16,1.33,.8,G,.77)]}

def spin(l,path,ink,width,r,phase,style,rng):
    p = resample(path,.32)
    u = np.linspace(0,1,len(p)); t = 1-u
    dx,dy = p[-1]-p[0]
    n = .35*normals(p)+.65*np.array([-dy,dx])/np.hypot(dx,dy)
    axis = np.c_[n[:,1],-n[:,0]]
    hue = ramp(u,list(zip([0,.28,.55,.82,1], PAINT[ink])))
    # Spin opens behind the pearl, then drifts out into ragged mist.
    envelope = (1-np.exp(-4*t))*(.76+.44*np.sin(pi*t)) * width/1.92
    tint = {"silk":.24,"prism":.58,"fan":.74}[style]
    for j,(rad,turns,offset,colour,flux) in enumerate(SPINS[style]):
        angle = phase + 2*pi*(offset + turns*(t-.46)) + .21*np.sin(5*t+phase+j)
        z = np.cos(angle); y = np.sin(angle)
        q = p + (n*y[:,None]+axis*(.18*z[:,None]))*(rad*envelope)[:,None]
        life = smoothstep(.03*j,.32+.042*j,u)*(.54+.46*u)
        split = tint*smoothstep(.99,.74,u)
        pigment = hue + (colour-hue)*split[:,None]
        depth = .64+.36*z
        light = pigment*(flux*life*depth)[:,None]
        # A sharp lit edge and a soft translucent shoulder on its trailing side.
        ds = np.linalg.norm(np.gradient(q,axis=0),axis=1)*SS**2
        l.add("lines",*q.T,light*ds[:,None])
        spread = (.75+.65*z)*envelope*(1.65 if style=="silk" else 1.18)
        for v in np.linspace(-1,1,9):
            shoulder = q + n*((v+.5)*spread)[:,None]
            l.add("smoke",*shoulder.T,light*(ds*.21*(1-.68*v*v))[:,None])
        for kind,count,scatter,strength in [("smoke",.76,4,.59),("lines",.19,3,.72),("lines",.015,7,8)]:
            ix = rng.integers(0,len(q),int(len(q)*count))
            flecks = q[ix]+rng.normal(size=(len(ix),2))*(.6+scatter*envelope[ix,None])
            l.add(kind,*flecks.T,light[ix]*rng.exponential(strength,(len(ix),1)))
    l.heads.append((p[-1],r,PAINT[ink][-1]))
