#!/usr/bin/env python3
"""Gives a packed zero library a .NET side, so one reference works for both.

Usage: sdk/dotnet-side.py PACKAGE.nupkg [--dll FILE] ID=VERSION...

A native build takes lib/zero03 and the dependencies that dotnet pack wrote. A
.NET 11 build takes what this adds: Microsoft's packages as dependencies, and
the dll, or nothing (_._). dotnet pack can't do this: it lists
dependencies only for the frameworks a project builds, and a zero project that
builds for .NET depends on ZeroCSharp.Dotnet.Net, which a C# program with
ZeroTarget=dotnet refuses (ZERO016).
"""
import argparse
import os
import sys
import zipfile
from xml.sax.saxutils import quoteattr

FRAMEWORK = "net11.0"

parser = argparse.ArgumentParser()
parser.add_argument("package")
parser.add_argument("--dll")
parser.add_argument("dependencies", nargs="+", metavar="ID=VERSION")
args = parser.parse_args()

group = f'      <group targetFramework="{FRAMEWORK}">\n'
for dependency in args.dependencies:
    name, _, version = dependency.partition("=")
    if not name or not version:
        sys.exit(f"{dependency}: not ID=VERSION")
    group += f'        <dependency id={quoteattr(name)} version={quoteattr(version)} exclude="Build,Analyzers" />\n'
group += "      </group>\n"


def with_group(nuspec):
    if FRAMEWORK in nuspec:
        sys.exit(f"{args.package} already has a {FRAMEWORK} side")
    # The empty group is for native builds: without one they'd match nothing.
    nuspec = nuspec.replace("<dependencies />", "<dependencies>\n      <group />\n    </dependencies>")
    if nuspec.count("</dependencies>") != 1 or "<group" not in nuspec:
        sys.exit(f"{args.package}: unexpected .nuspec:\n{nuspec}")
    head, tail = nuspec.split("</dependencies>")
    return head.rstrip(" ") + group + "    </dependencies>" + tail


with zipfile.ZipFile(args.package) as old:
    files = [(entry, old.read(entry)) for entry in old.infolist()]
nuspecs = [entry.filename for entry, _ in files if entry.filename.endswith(".nuspec")]
if len(nuspecs) != 1:
    sys.exit(f"{args.package}: {len(nuspecs)} .nuspec files")
files = [(entry, with_group(data.decode("utf-8-sig")).encode() if entry.filename == nuspecs[0] else data)
         for entry, data in files]

changed = args.package + ".tmp"
with zipfile.ZipFile(changed, "w") as new:
    for entry, data in files:
        new.writestr(entry, data, zipfile.ZIP_DEFLATED)
    if args.dll:
        new.write(args.dll, f"lib/{FRAMEWORK}/{os.path.basename(args.dll)}", zipfile.ZIP_DEFLATED)
    else:
        new.writestr(f"lib/{FRAMEWORK}/_._", b"")
os.replace(changed, args.package)
