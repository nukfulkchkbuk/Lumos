"""Collect licence files from the exact packages used in this build."""
import importlib.metadata as md
import json
from pathlib import Path
import shutil
import sys

dest = Path(sys.argv[1])
shutil.copyfile("NAudio-LICENSE.txt",dest/"NAudio-LICENSE.txt")
shutil.copyfile(Path(sys.base_prefix)/"LICENSE.txt",dest/"Python.txt")
for line in Path("requirements-lock.txt").read_text().splitlines():
    name,version = line.split("==")
    dist = md.distribution(name)
    assert dist.version == version, name
    notices = [f for f in dist.files if ".dist-info/licenses/" in str(f)]
    if not notices:
        raise RuntimeError(f"Missing licence for {name}")
    for file in notices:
        shutil.copyfile(dist.locate_file(file), dest / f"{name}-{version}-{file.name}")

assets=json.loads(Path("native/obj/project.assets.json").read_text(encoding="utf-8-sig"))
for name in ("microsoft.windowsdesktop.app.runtime.win-x64","microsoft.netcore.app.runtime.win-x64"):
    dependencies=next(iter(assets['project']['frameworks'].values()))['downloadDependencies']
    version=next(pkg['version'].strip('[]').split(',')[0] for pkg in dependencies
                 if pkg['name'].lower()==name)
    path=name+'/'+version
    base=next(Path(folder)/path for folder in assets['packageFolders'] if (Path(folder)/path).is_dir())
    for file in base.iterdir():
        if file.name.upper().startswith(("LICENSE","THIRD-PARTY-NOTICES")):
            shutil.copyfile(file,dest/(name+"-"+file.name))
