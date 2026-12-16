"""B450 · Billow with three refinements of Veil."""
from pathlib import Path
import sys, os
import numpy as np
from PIL import Image
from functools import cache
here = Path(__file__).resolve().parent
sys.path.insert(0,str(here)); os.chdir(here)
import compose, wordmark, scene, drift

SOLOS = ['silk','prism','fan','tide']
CHOICES = {s:('billow',s) for s in SOLOS}

@cache
def layer(name):
    return drift.draw(name,name in SOLOS)

@cache
def setting(small):
    svg,_,_,keep = wordmark.overlay_svg('FFX|U',small=small,frame_style='slim')
    for check in ['<text','<image','font-family','href','data:']:
        assert check not in svg
    over = compose.rsvg(svg,1024)
    mask = compose.rsvg(wordmark.mask_svg(),1024)[...,3]
    return svg, over, mask, compose.keep_out(keep)


def render(name,stream,solo,sky,small):
    svg,over,alpha,keep = setting(small)
    tag = 'opt-'+name+('-small' if small else '')
    bg = sky['bg'].copy()
    if small:
        bg[640:] = .35*bg[640:]+.65*drift.gaussian(bg,17,8)[640:]
    glow = (.74 if small else 1.)*layer(stream) + (.28 if small else .86)*layer(solo)
    glow *= keep[...,None]
    refl = np.zeros_like(glow)
    refl[640:] = glow[640:256:-1]
    refl = drift.gaussian(refl,6,1)
    refl *= (.14*np.clip(.6+.5*sky['waves'],0,2)*np.clip((1024-np.arange(1024)[:,None])/384,0,1))[...,None]
    light = np.maximum(0,glow+refl+sky['stars']*(.3 if small else 1))
    lum = light.max(axis=-1,keepdims=True)
    hue = light/np.maximum(lum,.000001)
    white = np.clip((lum-1.5)/3.5,0,1)**1.5
    lit = (1-np.exp(-lum))*(hue*(1-white)+white)
    rgb = 1-(1-bg)*(1-lit)
    rgb = rgb*(1-over[...,3:4])+over[...,:3]*over[...,3:4]
    rgb = rgb*alpha[...,None]+np.array([.29,.2,.05])*(1-alpha[...,None])
    rgba = np.dstack([compose.to_srgb8(rgb),compose.to_srgb8(alpha)])
    assert not rgba[::1023,::1023,3].any()
    Image.fromarray(rgba).save(tag+'-1024.png')
    Path(tag+'-overlay.svg').write_text(svg)
    print(tag,flush=True)

if __name__=='__main__':
    if not Path('sky.npz').exists():
        np.savez('sky.npz',**scene.render(seed=26061))
    sky = dict(np.load('sky.npz'))
    for name in [i for i in sys.argv[1:] if i not in ('--draft',)] or CHOICES:
        curr,solo = CHOICES[name] if name in CHOICES else name.split('+')
        assert curr in drift.CURRENT and solo in SOLOS
        render(name,curr,solo,sky,False)
        if '--draft' not in sys.argv:
            render(name,curr,solo,sky,True)
