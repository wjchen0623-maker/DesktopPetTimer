"""Sample the same rig curves used by WPF and export review images."""
import json
import math
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from art_paths import ARCHIVIST, NOD, SHARED, SPARXIE, WAVE

GALLERY_DATA = Path(__file__).resolve().parent / "Preview"


def values(keys, t):
    data = np.asarray(keys, dtype=float)
    i = np.searchsorted(data[:,0],t,side="right")-1
    if i < 0 or i == len(data)-1:
        return data[max(0,i),1:]
    slopes = np.diff(data[:,1:],axis=0) / np.diff(data[:,0,None],axis=0)
    def tangent(i):
        if i == 0 or i == len(slopes):
            return 0
        a, b = slopes[i-1], slopes[i]
        return np.divide(2*a*b,a+b,out=np.zeros_like(a),where=a*b>0)
    dt = data[i+1,0]-data[i,0]
    u = (t-data[i,0])/dt
    return (data[i,1:] + (data[i+1,1:]-data[i,1:])*u*u*(3-2*u) +
            dt*u*(1-u)*((1-u)*tangent(i)-u*tangent(i+1)))


def rot(angle):
    a = math.radians(angle)
    return np.array([[math.cos(a),-math.sin(a)],[math.sin(a),math.cos(a)]])


class Preview:
    def __init__(self, name, width, rigs, images):
        self.width = width
        self.size = (width, width*3//2)
        self.rig = json.loads((rigs / (name+".json")).read_text())
        self.rest = Image.open(images/self.rig["rest"]).convert("RGBa").resize(self.size,Image.Resampling.LANCZOS)
        self.layers = []
        for layer in self.rig["layers"]:
            original = Image.open(rigs/layer["file"]).convert("RGBa")
            scale = min(1, width/1024*1.5)
            texture = original.resize((max(1,round(original.width*scale)),max(1,round(original.height*scale))),Image.Resampling.LANCZOS)
            self.layers.append((layer,texture,np.array([texture.width/original.width,texture.height/original.height])))

    def frame(self, t):
        rig = self.rig
        amount, = values(rig["contact"],t)
        if amount <= 0 or t >= rig["duration"]: return self.rest.convert("RGBA")
        canvas = Image.new("RGBA",self.size)
        for layer, texture, scale in self.layers:
            x,y,angle,sx,sy,opacity = values(layer["keys"],t)
            if opacity == 0: continue
            axis = layer["axis"]
            mat = rot(axis+angle) @ np.diag([sx,sy]) @ rot(-axis)
            inv = np.linalg.inv(mat)
            offset = layer["pivot"] - inv @ [x,y] - np.array(layer["box"][:2])
            mapping = scale[:,None] * np.column_stack((inv*(1024/self.width),offset))
            moved = texture.transform(self.size,Image.Transform.AFFINE,mapping.flatten(),Image.Resampling.BICUBIC).convert("RGBA")
            if opacity < 1: moved.putalpha(moved.getchannel("A").point(lambda v:round(v*opacity)))
            canvas.alpha_composite(moved)
        return Image.blend(self.rest,canvas.convert("RGBa"),amount).convert("RGBA")


# The eyes clear the edge, hesitate, then the body rises. A brief overshoot
# settles at y=0 and the timer digits travel with the painted screen.
ENTRANCE = json.loads((SHARED/"PeekEntrance.json").read_text(encoding="utf-8"))["offsets"]


def entrance(source,t):
    x,y = values(ENTRANCE,t)
    canvas = Image.new("RGBA",source.size)
    canvas.alpha_composite(source,(round(x*source.width),round(y*source.height)))
    return canvas


def sheet(frames, path, labels=None):
    margin = 14
    w,h = frames[0].size
    out = Image.new("RGB",((w+margin)*len(frames)+margin,h+margin*2+(29 if labels else 0)), "#ebe6df")
    draw = ImageDraw.Draw(out)
    font = ImageFont.truetype("C:/Windows/Fonts/msyh.ttc", 15) if labels else None
    for i,f in enumerate(frames):
        left = margin+i*(w+margin)
        draw.rectangle((left,margin,left+w-1,margin+h-1),fill="#faf7f2")
        out.paste(f,(left,margin),f)
        if labels: draw.text((left,margin+h+6),labels[i],fill="#403d39",font=font)
    out.save(path)


def main():
    GALLERY_DATA.mkdir(exist_ok=True)
    # Browsers can load this static script when the gallery is opened from disk.
    (GALLERY_DATA/"Entrance.js").write_text("const entrance = " + json.dumps(ENTRANCE) + ";\n",encoding="utf-8")
    for role, motion, name in [(SPARXIE, WAVE, "Wave"), (ARCHIVIST, NOD, "ArchivistNod")]:
        proofs = role / "Previews"
        proofs.mkdir(parents=True, exist_ok=True)
        player = Preview(name,288,motion,role/"Portraits"/"Standard")
        times = range(0,player.rig["duration"]+1,40)
        frames = [player.frame(t) for t in times]
        frames[0].save(proofs/(name+".webp"),save_all=True,append_images=frames[1:],
                       duration=[40]*(len(frames)-1)+[720],loop=0,quality=90,method=4)
        if name=="Wave":
            sheet([player.frame(t) for t in [0,180,290,410,720,930,2130,2400]],
                  proofs/"Wave-poses.png")
    source = Preview("Wave",216,WAVE,SPARXIE/"Portraits"/"Standard").rest.convert("RGBA")
    sheet([entrance(source,t) for t in [340,650,1040,1640]],
          SPARXIE/"Previews"/"Entrance.png",["眼睛露出","探头停顿","扶表起身","站稳归位"])


if __name__ == "__main__":
    main()
