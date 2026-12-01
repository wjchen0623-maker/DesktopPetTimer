"""Turn one template-compatible frontal portrait into a local greeting study."""
import argparse
import hashlib
import json
import re
import shutil
from pathlib import Path
from uuid import uuid4

import numpy as np
from PIL import Image
from author import SIZE, make_nod
from art_paths import SHARED
from pack_character import pack
from preview import Preview


def find_display(image):
    # Search for a wide, dark, nearly solid band near the centre of the chest.
    pixels = np.asarray(image)
    dark = (pixels[:,:,:3].max(axis=2)<48) & (pixels[:,:,3]>220)
    candidates = []
    for y in range(320,730):
        edges = np.diff(np.r_[False,dark[y],False].astype(int))
        for left,right in zip(np.where(edges==1)[0],np.where(edges==-1)[0]):
            if left < 512 < right and 170 < right-left < 370:
                candidates.append((y,left,right))
    groups = []
    for row in candidates:
        if not groups or row[0] != groups[-1][-1][0]+1: groups.append([])
        groups[-1].append(row)
    options = [g for g in groups if 38 <= len(g) <= 130]
    if not options:
        raise ValueError("未识别出胸前横向黑色表盘。可用 --anchors 指定含 screen、neck 和 head 的制作配置。")
    group = max(options,key=lambda g:len(g)*np.median([r-l for _,l,r in g]))
    left = int(np.percentile([l for _,l,_ in group],85))+6
    right = int(np.percentile([r for _,_,r in group],15))-6
    return [left,group[0][0]+6,right,group[-1][0]-6]


def create(source, destination, anchors=None, name=None, character_id=None):
    if destination.exists(): raise ValueError("输出目录已存在，请选择一个新的目录。")
    name = (name or source.stem).strip()
    character_id = character_id or "pet-" + hashlib.sha256(name.encode("utf-8")).hexdigest()[:12]
    if not 0 < len(name) <= 80 or not re.fullmatch("[a-z0-9][a-z0-9-]{0,63}",character_id):
        raise ValueError("请填写角色名称；ID 使用小写英文字母、数字、短横线，最长 64 位。")
    image = Image.open(source).convert("RGBA")
    if abs(image.width/image.height - 2/3) > .015 or image.getchannel("A").getextrema()[0] != 0:
        raise ValueError("请输入透明背景、宽高比 2:3 的正面全身立绘。")
    image = image.resize(SIZE,Image.Resampling.LANCZOS)
    if anchors:
        layout = json.loads(anchors.read_text(encoding="utf-8-sig"))
        box, neck, head = layout["screen"], layout["neck"], layout["head"]
    else:
        box = find_display(image)
        neck = [round((box[0]+box[2])/2), round(box[1]*.54)]
        head = [neck[0],round(neck[1]*.66)]
    spec = dict(id="Greeting",image="Portraits/Standard/Standing.png",screen=box,neck=neck,head=head)
    destination.parent.mkdir(parents=True,exist_ok=True)
    out = destination.parent / (".portrait-" + uuid4().hex)
    out.mkdir()
    try:
        portraits = out/"Portraits"/"Standard"
        motion = out/"Animations"/"nod"
        previews = out/"Previews"
        entry = out/"Animations"/"entry"
        for folder in (portraits, previews, entry):
            folder.mkdir(parents=True)
        image.save(out/spec["image"])
        (out/"character.json").write_text(json.dumps(spec,indent=2),encoding="utf-8")
        make_nod(spec,out/spec["image"],motion)
        player = Preview(spec["id"],1024,motion,portraits)
        for t,pose_name in [(390,"Lowering"),(680,"Nod")]:
            player.frame(t).save(portraits/(pose_name+".png"))
        player = Preview(spec["id"],288,motion,portraits)
        frames = [player.frame(t) for t in range(0,1501,40)] + [player.frame(1500)]
        frames[0].save(previews/"Greeting.webp",save_all=True,append_images=frames[1:],
                       duration=[40]*(len(frames)-1)+[700],loop=0,quality=90)
        left, top, right, bottom = box
        common = dict(style="立绘", screen=[left/1024,top/1536,(right-left)/1024,(bottom-top)/1536],
                      head=[head[0]/1024,head[1]/1536])
        standing = dict(common,id="standing",label="捧表站姿",image="Standing.png",
                        actions=[dict(id="nod",label="轻轻点头",rig="Greeting.json")])
        lowered = dict(common,id="lowered",label="低头 · 静态",image="Nod.png")
        definition = dict(version=1,id=character_id,name=name,entrance="PeekEntrance.json",poses=[standing,lowered])
        shutil.copyfile(SHARED/"PeekEntrance.json",entry/"PeekEntrance.json")
        manifest = out/"pet.json"
        manifest.write_text(json.dumps(definition,ensure_ascii=False,indent=2),encoding="utf-8")
        pack(manifest,out/"character.petpack")
        out.rename(destination)
    finally:
        if out.exists():
            # Only the staging folder we just created can be cleaned on failure.
            if out.resolve().parent != destination.parent.resolve() or not out.name.startswith(".portrait-"):
                raise RuntimeError(f"意外的临时目录：{out}")
            shutil.rmtree(out)
    print(destination, "screen",box,"neck",neck)


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("image",type=Path);p.add_argument("output",type=Path)
    p.add_argument("--anchors",type=Path,help="Use hand-adjusted neck, head and screen coordinates")
    p.add_argument("--name",help="角色在形象选择器中的名称")
    p.add_argument("--id",help="角色包的稳定 ID。更新同一角色时沿用此值")
    args=p.parse_args();create(args.image,args.output,args.anchors,args.name,args.id)
