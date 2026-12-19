"""Assemble a v1 .petpack from pet.json and the PNG/JSON assets it uses."""
import argparse
import json
import os
import re
from collections import defaultdict
from pathlib import Path
from uuid import uuid4
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile
from art_paths import SHARED


def pack(manifest, destination):
    root = manifest.parent
    definition = json.loads(manifest.read_text(encoding="utf-8-sig"))
    persona_path = root / "Persona.md"
    persona = None
    if persona_path.is_file():
        persona = persona_path.read_text(encoding="utf-8-sig").strip()
        if definition.get("chatPersona") is not None or not 1 <= len(persona.encode("utf-16-le")) // 2 <= 3000:
            raise ValueError("Persona.md 须有 1 至 3000 字，且同一角色只指定一份默认性格")
        definition["chatPersona"] = persona
    files = {}
    # v1 archives stay flat. Both the earlier flat authoring projects and
    # the runtime sections of modular character projects can supply assets.
    candidates = defaultdict(list)
    sections = [root.iterdir(), (root/"Portraits").rglob("*"), (root/"Animations").rglob("*"),
                (root/"UI").glob("*.json")]
    for section in sections:
        for path in section:
            if path.suffix.lower() in {".png",".json"} and path.is_file():
                candidates[path.name.casefold()].append(path)

    def asset(name):
        if not isinstance(name, str) or not re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9_.-]{0,99}\.(?:json|png)", name, re.I):
            raise ValueError(f"角色包使用 PNG 和 JSON 文件名，无法加入 {name!r}")
        matches = candidates[name.casefold()]
        if not matches and name == "PeekEntrance.json":
            path = SHARED / name
            files[name.casefold()] = path
            return path
        if not matches:
            raise ValueError(f"找不到运行素材 {name}，请检查角色根目录、Portraits 和 Animations")
        if len(matches) > 1:
            raise ValueError(f"角色内运行素材重名 {name}：" + "、".join(str(p.relative_to(root)) for p in matches))
        path = matches[0]
        if not path.resolve().is_relative_to(root.resolve()):
            raise ValueError(f"素材指向角色目录之外：{name}")
        if name.lower() == "pet.json" or name.lower() in files and files[name.lower()].name != name:
            raise ValueError(f"角色包内文件名冲突：{name}")
        files[name.lower()] = path
        return path

    if definition.get("version") != 1:
        raise ValueError("请使用 version 1 的角色清单")
    # Root-level reminder profiles travel with the character, independent of pet.json.
    if (root / "Reminders.json").is_file():
        profile = json.loads(asset("Reminders.json").read_text(encoding="utf-8-sig"))
        if not isinstance(profile, dict):
            raise ValueError("Reminders.json 须为对象")
        if profile.get("voice") is not None and definition.get("reminderVoice") is not None:
            raise ValueError("请在 Reminders.json 的 voice 和 pet.json 的 reminderVoice 中择一配置日程台词")
    if definition.get("thoughtBubble"):
        asset(definition["thoughtBubble"])
    for pose in definition["poses"]:
        asset(pose["image"])
        for action in pose.get("actions", []):
            if "rig" not in action:
                raise ValueError(f"可分发动作需要独立的分层 rig：{action.get('id')}")
            rig = json.loads(asset(action["rig"]).read_text(encoding="utf-8-sig"))
            if rig["rest"] != pose["image"]:
                raise ValueError("动作的 rest 必须与该姿态的 image 一致")
            for layer in rig["layers"]:
                asset(layer["file"])
    if definition.get("alertEffects"):
        effects = json.loads(asset(definition["alertEffects"]).read_text(encoding="utf-8-sig"))
        for effect in effects:
            if effect.get("image"):
                asset(effect["image"])
            for name in effect.get("images") or ():
                asset(name)
    if definition.get("entrance"):
        asset(definition["entrance"])
    destination.parent.mkdir(parents=True, exist_ok=True)
    staging = destination.with_name("." + uuid4().hex + ".tmp")
    try:
        with ZipFile(staging, "x") as archive:
            if persona is None:
                archive.write(manifest, "pet.json", compress_type=ZIP_DEFLATED)
            else:
                archive.writestr("pet.json", json.dumps(definition, ensure_ascii=False, indent=2), compress_type=ZIP_DEFLATED)
            for path in files.values():
                archive.write(path, path.name, compress_type=ZIP_STORED if path.suffix.lower()==".png" else ZIP_DEFLATED)
        os.replace(staging, destination)
    finally:
        staging.unlink(missing_ok=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    pack(args.manifest, args.output)
