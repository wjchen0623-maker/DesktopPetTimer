"""Build layered desktop art from registered, transparent 1024 x 1536 drawings."""
import argparse
import json
import math
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageOps

from art_paths import ARCHIVIST, SPARXIE, WAVE
SIZE = (1024, 1536)


def mask(points, feather=.8):
    result = Image.new("L", SIZE)
    ImageDraw.Draw(result).polygon(points, fill=255)
    return result.filter(ImageFilter.GaussianBlur(feather)) if feather else result


def cut(image, selection):
    result = image.copy()
    result.putalpha(ImageChops.multiply(image.getchannel("A"), selection))
    return result


def add(rig, name, im, pivot=(0, 0), axis=0, keys=None, *, out):
    box = im.getbbox(alpha_only=True)
    file = rig["id"] + "-" + name + ".png"
    im.crop(box).save(out / file)
    rig["layers"].append(dict(name=name, file=file, box=list(box), pivot=list(pivot),
                              axis=round(axis, 5), keys=keys or [[0, *pivot, 0, 1, 1, 1]]))


def write(rig, out):
    (out / (rig["id"] + ".json")).write_text(json.dumps(rig, indent=1), encoding="utf-8")
    return rig


def angle(a, b):
    return math.degrees(math.atan2(b[1] - a[1], b[0] - a[0]))


def limb(rig, label, image, selection, a, b, tracks, i, j):
    axis = angle(a, b)
    keys = []
    for row in tracks:
        p, q = row[i], row[j]
        rotation = (angle(p, q) - axis + 180) % 360 - 180
        scale = math.dist(p, q) / math.dist(a, b)
        keys.append([row[0], *p, round(rotation, 4), round(scale, 5), 1, 1])
    add(rig, label, cut(image, selection), a, axis, keys, out=WAVE)


def wave():
    WAVE.mkdir(parents=True, exist_ok=True)
    sources = SPARXIE / "Sources" / "wave"
    rest = Image.open(SPARXIE / "Portraits" / "Standard" / "Pet.png").convert("RGBA")
    up = Image.open(sources / "PortraitWaveHD.png").convert("RGBA")
    fill = Image.open(sources / "WaveClean.png").convert("RGBA")
    # Use the inpaint only where the resting left sleeve/fingers covered the art.
    sleeve = mask([(260,460),(339,398),(366,371),(382,352),(415,353),(426,412),
                   (393,450),(396,541),(431,551),(413,599),(376,626),(291,621),(258,583)], 4)
    body = Image.composite(fill, rest, sleeve)
    hair = mask([(365,280),(376,277),(367,416),(359,566),(349,654),(321,703),
                 (300,739),(313,767),(299,795),(335,930),(68,966),(66,555),(215,416)])
    rig = dict(id="Wave", rest="Pet.png", duration=2400, layers=[],
               contact=[[0,0],[85,0],[190,1],[2110,1],[2260,0],[2400,0]])
    hairKeys = [(0,0),(210,0),(490,.50),(700,-.45),(970,.34),(1240,-.36),
                (1480,.35),(1740,-.28),(1990,.42),(2210,-.18),(2330,0),(2400,0)]
    add(rig, "hair", cut(body, hair), (366,345), keys=[
        [t,366,345,v,1,1,1] for t,v in hairKeys], out=WAVE)
    # Five pixels of overlap keep the inside edge covered throughout follow-through.
    add(rig, "body", cut(body, ImageOps.invert(hair.filter(ImageFilter.MinFilter(11)))), out=WAVE)
    smile = mask([(444,153),(575,153),(581,190),(552,220),(511,229),(475,219),(443,190)], 5)
    add(rig, "smile", cut(up, smile), keys=[[t,0,0,0,1,1,v] for t,v in
        [(0,0),(160,0),(420,1),(1790,1),(2120,0),(2400,0)]], out=WAVE)
    shoulder, elbow, wrist = (413,340),(268,359),(312,212)
    upper = mask([(414,316),(395,307),(367,299),(350,299),(331,303),(308,308),
                  (274,316),(245,332),(230,350),(231,379),(245,397),(266,406),
                  (308,406),(348,402),(381,401),(401,404),(419,412),(426,382),(431,349)],1)
    forearm = mask([(281,194),(292,192),(332,209),(344,212),(339,236),(338,258),
                    (343,274),(337,290),(325,309),(319,335),(317,360),(307,380),
                    (284,396),(259,403),(230,398),(216,391),(213,376),(216,343),
                    (216,317),(219,301),(230,281),(231,249),(232,238),(239,230),
                    (260,225),(267,219),(274,201)], .65)
    # At the thumb the hand crosses the hair ribbon. The fingertip outline
    # elsewhere already exists in the transparent original and can be reused.
    handMask = mask([(247,76),(328,74),(334,128),(336,145),(343,162),
                     (347,165),(352,162),(358,154),(362,148),(369,144),(374,143),
                     (378,145),(380,147),(378,151),(371,159),(366,166),(360,176),
                     (355,188),(345,201),(338,207),(333,214),(329,217),(314,214),
                     (296,209),(286,203),(281,190),(278,169),(247,145)],.48)
    tracks = [
        # time, shoulder, elbow, wrist, palm rotation, open-hand scale
        (0,(414,351),(319,552),(351,520),80,.46),
        (100,(414,351),(319,552),(351,520),80,.46),
        (185,(413,349),(297,531),(324,491),58,.57),
        (290,(412,345),(260,472),(265,385),20,.82),
        (410,(412,339),(249,394),(275,250),-8,.98),
        (520,shoulder,elbow,wrist,0,1),
        (720,(413,339),(266,358),(286,204),-15,1),
        (930,(413,340),(271,361),(330,219),13,1),
        (1150,(413,339),(266,358),(284,203),-17,1),
        (1380,(413,340),(270,360),(329,217),12,1),
        (1570,shoulder,elbow,wrist,0,1),
        (1730,(413,340),(267,365),(307,219),-3,1),
        (1890,(413,341),(249,405),(269,276),-6,.96),
        (2010,(413,345),(264,478),(274,403),25,.79),
        (2130,(414,350),(303,537),(334,499),65,.52),
        (2220,(414,351),(319,552),(351,520),80,.46),
        (2400,(414,351),(319,552),(351,520),80,.46)]
    limb(rig,"upper-arm",up,upper,shoulder,elbow,tracks,1,2)
    # Preserve the original curled fingers as they leave and find the bezel.
    # Both hand shapes share the wrist and change only while the palm turns.
    opening = [0,0,.10,.82,1,1,1,1,1,1,1,1,1,.80,.10,0,0]
    grip = mask([(334,477),(338,471),(350,467),(365,471),(379,480),(384,488),
                 (379,493),(389,499),(389,506),(380,509),(388,513),(386,520),
                 (375,522),(377,529),(361,536),(345,536),(336,529),(330,506)],.8)
    add(rig,"grip",cut(rest,grip),(343,511),keys=[
        [row[0],*row[3],(row[4]-80)*.60,1,1,1-v] for row,v in zip(tracks,opening)], out=WAVE)
    add(rig,"hand",cut(up,handMask),wrist,keys=[
        [row[0],*row[3],row[4],row[5],row[5],v] for row,v in zip(tracks,opening)], out=WAVE)
    limb(rig,"forearm",up,forearm,elbow,wrist,tracks,2,3)
    return write(rig, WAVE)


def nod(config):
    spec = json.loads(config.read_text(encoding="utf-8-sig"))
    source = (config.parent / spec["image"]).resolve()
    return make_nod(spec, source, config.parent / "Animations" / "nod")


def make_nod(spec, source, out):
    out.mkdir(parents=True, exist_ok=True)
    im = Image.open(source).convert("RGBA")
    lo, hi = im.getchannel("A").getextrema()
    if im.size != SIZE or lo > 0 or hi < 245:
        raise ValueError("需要带透明背景的 1024 × 1536 PNG")
    cx, cy = spec["neck"]
    left, top, right, bottom = spec["screen"]
    if not (0 < cx < SIZE[0] and 0 < cy < top < bottom < SIZE[1] and 0 < left < right < SIZE[0]):
        raise ValueError("请核对颈部锚点和屏幕内框的像素坐标")
    region = mask([(0,0),(1024,0),(1024,cy+7),(cx+63,cy+7),(cx+40,cy),
                   (cx-35,cy),(cx-59,cy+15),(0,cy+15)],1)
    head = cut(im, region)
    torso = cut(im, ImageOps.invert(region.filter(ImageFilter.MinFilter(5))))
    rig = dict(id=spec["id"],rest=source.name,duration=1500,layers=[],contact=[[0,0],[170,0],[350,1],[1180,1],[1380,0],[1500,0]],
               screen=spec["screen"], head=spec["head"])
    add(rig,"body",torso,out=out)
    add(rig,"head",head,(cx,cy),keys=[
        [t,cx+x,cy+y,a,1,s,1] for t,x,y,a,s in
        [(0,0,0,0,1),(180,0,0,0,1),(600,3,9,2.6,.958),(820,3,9,2.6,.958),
         (1190,-.4,-.5,-.35,1.002),(1420,0,0,0,1),(1500,0,0,0,1)]],out=out)
    return write(rig,out)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--character", type=Path, help="Build the single-image nod only")
    args = parser.parse_args()
    if args.character:
        nod(args.character)
    else:
        wave()
        nod(ARCHIVIST / "character.json")
