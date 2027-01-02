#!/usr/bin/env python3
"""Check this integration's Astra Link declaration against the spec, before anyone else does.

    python tools/check-link.py [path to an AstraPlugins checkout]   (default: ../AstraPlugins, or ASTRA_PLUGINS)

What it checks, with the spec's own schemas and validator (AstraPlugins spec/games/schemas,
tools/schemalite.py):
  - astra-gi.toml passes manifest.schema.json (event words, tool names, the required result schema…);
  - every schema [integration.link] names exists and passes the restricted data-schema profile, and the
    context, every tool's result and every event's data the AI profile too, every trigger's data the
    trigger profile (link-v1.md section 6), and every schema file within the 4096 bytes gi-probe allows;
  - the skill file is within 16 KiB and starts with its frontmatter (without it the daemon drops the
    whole table), and there are at most 16 tools (24 with a game tool);
  - every name the plugin can hand the AI (sizes, fragility, directions, where, her work, goals, how her
    work ended) is in the enum it goes under (else the daemon answers bad_result).
Exit 0 when everything passes, 1 otherwise.
"""
import json
import os
import re
import sys
import tomllib

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PLUGINS = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.environ.get("ASTRA_PLUGINS", os.path.join(ROOT, "..", "AstraPlugins")))
SCHEMAS = os.path.join(PLUGINS, "spec", "games", "schemas")
if not os.path.isfile(os.path.join(PLUGINS, "tools", "schemalite.py")):
    sys.exit(f"check-link: no AstraPlugins checkout at {PLUGINS} (give its path, or set ASTRA_PLUGINS)")
sys.path.insert(0, os.path.join(PLUGINS, "tools"))
import schemalite  # noqa: E402  (the spec's own validator)

failures = []


def check(ok, what):
    print(("PASS " if ok else "FAIL ") + what)
    if not ok:
        failures.append(what)


def valid(doc, schema):
    try:
        schemalite.validate(doc, schema)
        return True, ""
    except schemalite.SchemaError as e:
        return False, str(e)


def load_json(path):
    with open(path, encoding="utf-8") as f:
        return json.load(f)


manifest_schema = load_json(os.path.join(SCHEMAS, "manifest.schema.json"))
data_profile = load_json(os.path.join(SCHEMAS, "link-v1-data-schema-profile.schema.json"))
ai_profile = load_json(os.path.join(SCHEMAS, "link-v1-ai-data-profile.schema.json"))
# A trigger's data names its properties as ids, each a {game_<key>} variable (link-v1.md section 6,
# "The trigger profile"); a spec from before it has no such file, and then the check is skipped.
trigger_path = os.path.join(SCHEMAS, "link-v1-trigger-data-profile.schema.json")
trigger_profile = load_json(trigger_path) if os.path.isfile(trigger_path) else None
# work_ended's data: a reason of the closed list and a progress count (link-v1.md section 6, "The
# work-ended profile"); a spec from before it has no such file, and then the check is skipped.
ended_path = os.path.join(SCHEMAS, "link-v1-work-ended-data-profile.schema.json")
ended_profile = load_json(ended_path) if os.path.isfile(ended_path) else None

with open(os.path.join(ROOT, "astra-gi.toml"), "rb") as f:
    manifest = tomllib.load(f)
ok, why = valid(manifest, manifest_schema)
check(ok, "astra-gi.toml passes manifest.schema.json" + (f": {why}" if why else ""))

link = manifest.get("integration", {}).get("link")
check(link is not None, "astra-gi.toml has [integration.link]")
link = link or {}

named = []  # (path, the stricter profile it must pass too or None, its name, what)
if "context" in link:
    named.append((link["context"], ai_profile, "the AI profile", "the context"))
for t in link.get("tools", []):
    named.append((t["params"], None, None, f"tool {t['name']}: params"))
    named.append((t["result"], ai_profile, "the AI profile", f"tool {t['name']}: result"))
for e in link.get("events", []):
    if "data" in e:
        named.append((e["data"], ai_profile, "the AI profile", f"event {e['name']}: data"))
        if e["name"] == "work_ended":
            named.append((e["data"], ended_profile, "the work-ended profile", f"event {e['name']}: data"))
for t in link.get("triggers", []):
    if "data" in t:
        named.append((t["data"], trigger_profile, "the trigger profile", f"trigger {t['name']}: data"))

for rel, stricter, stricter_name, what in named:
    if stricter_name == "the work-ended profile" and stricter is None:
        continue  # a stricter profile this spec does not have yet
    path = os.path.join(ROOT, rel)
    if not os.path.isfile(path):
        check(False, f"{what}: {rel} exists")
        continue
    doc = load_json(path)
    ok, why = valid(doc, data_profile)
    check(ok, f"{what}: {rel} passes the data-schema profile" + (f": {why}" if why else ""))
    if stricter is not None:
        ok, why = valid(doc, stricter)
        check(ok, f"{what}: {rel} passes {stricter_name}" + (f": {why}" if why else ""))

# The knowledge base (link-v1.md section 5, "Knowledge"; manifest.md section 2.6): Markdown files only,
# at most 256, each at most 256 KiB and 4 MiB in all, at most 4 folders deep, no link, a licence.
if "knowledge" in link:
    kroot = os.path.join(ROOT, link["knowledge"])
    check(os.path.isdir(kroot), f"the knowledge base {link['knowledge']} is a folder")
    check(bool(link.get("knowledge_licence")) and len(link.get("knowledge_licence", "")) <= 128,
          "the knowledge base declares its licence (knowledge_licence, at most 128 characters)")
    kfiles, ktotal, kbad = 0, 0, []
    for dirpath, dirnames, filenames in os.walk(kroot):
        depth = os.path.relpath(dirpath, kroot).count(os.sep) + (0 if dirpath == kroot else 1)
        if depth > 4:
            kbad.append(f"{os.path.relpath(dirpath, kroot)}: more than 4 folders deep")
        for d in dirnames:
            if os.path.islink(os.path.join(dirpath, d)):
                kbad.append(f"{d}: a link")
        for fn in filenames:
            fp = os.path.join(dirpath, fn)
            rel = os.path.relpath(fp, kroot)
            if os.path.islink(fp) or (hasattr(os.stat(fp), "st_nlink") and os.stat(fp).st_nlink > 1):
                kbad.append(f"{rel}: a link")
            if not fn.endswith(".md"):
                kbad.append(f"{rel}: not a .md file")
                continue
            size = os.path.getsize(fp)
            if size > 256 * 1024:
                kbad.append(f"{rel}: {size} bytes, over 256 KiB")
            try:
                open(fp, encoding="utf-8").read()
            except UnicodeDecodeError:
                kbad.append(f"{rel}: not UTF-8")
            kfiles += 1
            ktotal += size
    check(not kbad, "the knowledge base's files are Markdown, within their limits and no links" + (f": {'; '.join(kbad[:5])}" if kbad else ""))
    check(0 < kfiles <= 256 and ktotal <= 4 * 1024 * 1024,
          f"the knowledge base holds 1 to 256 files and at most 4 MiB ({kfiles} files, {ktotal} bytes)")

if "skill" in link:
    path = os.path.join(ROOT, link["skill"])
    check(os.path.isfile(path) and os.path.getsize(path) <= 16 * 1024, f"the skill {link['skill']} exists and is within 16 KiB")
# manifest.md section 2.6: 16 tools, 24 with a danger = "game" tool.
tool_cap = 24 if any(t.get("danger") == "game" for t in link.get("tools", [])) else 16
check(len(link.get("tools", [])) <= tool_cap, f"at most {tool_cap} tools")
for t in link.get("tools", []):
    # Astra prefixes "[From <name>, a game integration] " and caps the whole at 200 characters.
    room = 200 - len(f"[From {manifest['integration']['name']}, a game integration] ")
    check(len(t.get("description", "")) <= room, f"tool {t['name']}: its description fits beside Astra's prefix (<= {room} characters)")


# The daemon reads the skill's name from its frontmatter: a skill without one loses the whole table.
if "skill" in link:
    with open(os.path.join(ROOT, link["skill"]), encoding="utf-8") as f:
        head = f.read(400)
    check(re.match(r"---\nname: [a-z0-9_-]+\ndescription: .+\n---\n", head.replace("\r\n", "\n")) is not None,
          "the skill starts with its frontmatter (name, description)")

# link-v1.md §5 "Actions in the game": a GI with a game tool declares a low stops tool.
tools_decl = link.get("tools", [])
if any(t.get("danger") == "game" for t in tools_decl):
    check(any(t.get("stops") is True for t in tools_decl), "a game tool is there, so is a stops = true tool (game-without-stop)")
check(all(t.get("danger") == "low" for t in tools_decl if t.get("stops") is True), "every stops tool is low (stops-not-low)")


def source(name):
    with open(os.path.join(ROOT, name), encoding="utf-8") as f:
        return f.read()


def returns(src, method):
    """The string literals a C# method returns (its body up to the first line closing at 8 spaces)."""
    m = re.search(r"static string " + method + r"\(.*?\n        \}\n", src, re.S)
    return set(re.findall(r'return "([a-z0-9_]+)"', m.group(0))) if m else None


def prop(rel, name):
    return set(load_json(os.path.join(ROOT, "astra", rel))["properties"][name]["enum"])


link_src, valuables_src, world_src, work_src = source("RepoLink.cs"), source("Valuables.cs"), source("RepoWorld.cs"), source("Work.cs")

sizes = set(re.findall(r'case "[A-Za-z]+": return "([a-z_]+)";', valuables_src)) | {"unknown"}
for rel, name in (("tools/valuables_nearby.result.json", "nearest_size"), ("tools/what_is_this.result.json", "size"), ("tools/carry.result.json", "size")):
    check(sizes <= prop(rel, name), f"Valuables.Size returns only {rel}'s {name} names")

frag = set(re.findall(r'\? "([a-z_]+)"|: "([a-z_]+)";', re.search(r"static string Fragility\(.*?\n        \}\n", link_src, re.S).group(0)))
frag = {a or b for a, b in frag}
for rel, name in (("tools/valuables_nearby.result.json", "nearest_fragility"), ("tools/what_is_this.result.json", "fragility")):
    check(bool(frag) and frag <= prop(rel, name), f"RepoLink.Fragility returns only {rel}'s {name} names")

dirs = set(re.findall(r'"([a-z_]+)"', re.search(r"static string Direction\(.*?\n        \}\n", link_src, re.S).group(0)))
for rel, name in (("tools/valuables_nearby.result.json", "nearest_direction"), ("tools/monsters_nearby.result.json", "nearest_direction"), ("tools/where_is.result.json", "direction")):
    check(dirs <= prop(rel, name), f"RepoLink.Direction returns only {rel}'s {name} names")

height = set(re.findall(r'"([a-z_]+)"', re.search(r"static string Height\(.*?\n        \}\n", link_src, re.S).group(0)))
for rel, name in (("tools/valuables_nearby.result.json", "nearest_height"), ("tools/monsters_nearby.result.json", "nearest_height"), ("tools/where_is.result.json", "height")):
    check(height <= prop(rel, name), f"RepoLink.Height returns only {rel}'s {name} names")

kinds = set(re.findall(r'"([a-z_]+)"', re.search(r"Kinds = new HashSet<string>.*?};", source("Monsters.cs"), re.S).group(0))) | {"other"}
for rel, name in (("tools/monsters_nearby.result.json", "nearest_kind"), ("context.json", "nearest_monster")):
    check(len(kinds) > 1 and kinds == prop(rel, name) - {"none"}, f"Monsters.Kind returns exactly {rel}'s {name} names")

where = set(re.findall(r'"([a-z]+)"', re.search(r"public static string Where =>[^;]+;", world_src).group(0)))
for rel, name in (("context.json", "where"), ("tools/haul_status.result.json", "where")):
    check(where <= prop(rel, name), f"RepoWorld.Where is only {rel}'s {name} names")

tasks = set(re.findall(r'public override string Task => (?:collect \? )?"([a-z_]+)"(?: : "([a-z_]+)")?', work_src))
tasks = {t for pair in tasks for t in pair if t} | {"idle"}
check(tasks <= prop("context.json", "her_work"), "Work's tasks are context.her_work's names")
check((tasks - {"idle"}) | {"nothing"} <= prop("tools/stop_work.result.json", "was"), "Work's tasks are stop_work's was names")

ends = re.search(r"public enum End \{ ([a-z_, ]+) \}", work_src).group(1).split(", ")
check(set(ends) - {"none"} <= prop("events/work_ended.json", "reason"), "Work.End (but none) is in work_ended's reason enum")

goals = set(re.findall(r'Set\("goal", "([a-z_]+)"\)', link_src))
check(bool(goals) and goals <= prop("events/goal_reached.json", "goal"), "RepoLink's goals are goal_reached's names")

# gi-probe (the catalogue's check) refuses a Link schema file over 4096 bytes: link-invalid, too-large.
for dirpath, _, names in os.walk(os.path.join(ROOT, "astra")):
    for name in sorted(n for n in names if n.endswith(".json")):
        path = os.path.join(dirpath, name)
        size = os.path.getsize(path)
        check(size <= 4096, f"{os.path.relpath(path, ROOT).replace(os.sep, '/')} is within gi-probe's 4096 bytes ({size})")

print(f"\n{len(failures)} failed" if failures else "\nall passed")
sys.exit(1 if failures else 0)
