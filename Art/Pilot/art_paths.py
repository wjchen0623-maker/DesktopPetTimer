"""Project artwork paths shared by the authoring tools, including Blender."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CHARACTERS = ROOT / "Assets" / "Characters"
SHARED = ROOT / "Assets" / "Shared"
SPARXIE = CHARACTERS / "sparxie"
ARCHIVIST = CHARACTERS / "archivist"
WAVE = SPARXIE / "Animations" / "wave"
NOD = ARCHIVIST / "Animations" / "nod"
