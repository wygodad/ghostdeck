"""designer-guard.py: fail when a WinForms designer file appears in the repository.

GhostDeck switches off the WinForms designer analyzer WFO1000 in .editorconfig, because it has
no designer files: every control is built and laid out in code, so the rule guards nothing and
would only add identical attributes. The moment someone starts laying out a form in the Visual
Studio designer, a *.Designer.cs or a *.resx file appears and the rule matters again. This check
makes that moment visible in CI instead of leaving the rule off by accident.

Usage: python tools/designer-guard.py   (exit code 0 = no designer files, 1 = found)
"""
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SKIP = {"bin", "obj", ".git", ".vs", "release", "publish"}

found = []
for path in ROOT.rglob("*"):
    if any(part in SKIP for part in path.relative_to(ROOT).parts):
        continue
    name = path.name.lower()
    if path.is_file() and (name.endswith(".designer.cs") or name.endswith(".resx")):
        found.append(path.relative_to(ROOT).as_posix())

if found:
    print("WFO1000 is disabled, but a designer file appeared: re-enable the rule "
          "(remove dotnet_diagnostic.WFO1000.severity from .editorconfig) and mark the properties.")
    for f in found:
        print("  " + f)
    sys.exit(1)
print("OK - no WinForms designer files, WFO1000 may stay off")
