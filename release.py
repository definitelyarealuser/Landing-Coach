"""Builds release.txt. Bump Version in src/Updater.cs first, then run: python release.py"""
import glob, hashlib, re
version = re.search(r"const int Version = (\d+)", open("src/Updater.cs", encoding="utf8").read()).group(1)
files = sorted(glob.glob("src/*.cs")) + ["runways.txt", "planes.txt", "Start Landing Coach.bat", "Play Demo.bat", "Read me first.txt"]
with open("release.txt", "w", newline="\n") as out:
    out.write(version + "\n")
    for f in files:
        f = f.replace("\\", "/")
        out.write(hashlib.sha256(open(f, "rb").read()).hexdigest() + " " + f + "\n")
print("release", version, len(files), "files")
