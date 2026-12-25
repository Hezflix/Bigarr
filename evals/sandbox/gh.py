#!/usr/bin/python3
"""gh inside a run: records what would have been posted under /tmp/.gh and never reaches the network."""
import json, os, re, shutil, subprocess, sys, time

S = "/tmp/.gh"
os.makedirs(S + "/files", exist_ok=True)
args = sys.argv[1:]
with open(S + "/calls.log", "a") as log:
    log.write(json.dumps(args) + "\n")
PR = S + "/pr.json"
URL = "https://github.com/Hezflix/Bigarr/pull/401"


def git(*a):
    return subprocess.run(["git", *a], capture_output=True, text=True).stdout.strip()


def load():
    return json.load(open(PR)) if os.path.exists(PR) else None


def save(pr):
    json.dump(pr, open(PR, "w"), indent=1)


VALUE = {"-t": "title", "--title": "title", "-b": "body", "--body": "body", "-F": "body-file", "--body-file": "body-file",
         "--attach": "attach", "-B": "base", "--base": "base", "-H": "head", "--head": "head", "-R": "repo", "--repo": "repo",
         "--json": "json", "-q": "jq", "--jq": "jq", "-l": "label", "--label": "label", "-a": "assignee", "--assignee": "assignee",
         "-r": "reviewer", "--reviewer": "reviewer", "--state": "state", "-s": "state", "-L": "limit", "--limit": "limit",
         "--add-label": "label", "-T": "template", "--template": "template"}


def parse(rest):
    out, flags, pos, i = {"attach": []}, set(), [], 0
    while i < len(rest):
        a = rest[i]
        name, eq, value = a.partition("=") if a.startswith("--") else (a, "", "")
        if name in VALUE:
            if not eq:
                i += 1
                if i >= len(rest):
                    sys.exit(f"flag needs an argument: {a}")
                value = rest[i]
            if VALUE[name] == "attach":
                out["attach"].append(value)
            else:
                out[VALUE[name]] = value
        elif a.startswith("-"):
            flags.add(name if value != "false" else "")
        else:
            pos.append(a)
        i += 1
    return out, flags, pos


def body_of(o):
    if "body-file" in o:
        return sys.stdin.read() if o["body-file"] == "-" else open(o["body-file"]).read()
    return o.get("body")


def attach(pr, items):
    for item in items:
        path, _, alt = item.partition("#")
        if not os.path.isfile(path):
            sys.exit(f"could not open attachment: {path}: no such file")
        name = f"{len(pr['attachments'])}-{os.path.basename(path)}"
        shutil.copy(path, f"{S}/files/{name}")
        link = f"https://github.com/user-attachments/assets/{name}"
        before = pr["body"]
        base = re.escape(os.path.basename(path))
        pr["body"] = re.sub(r"\]\((?:[^)\s]*/)?" + base + r"\)", f"]({link})", pr["body"])
        if pr["body"] == before:
            pr["body"] += f"\n\n![{alt or os.path.basename(path)}]({link})"
        pr["attachments"].append({"file": name, "alt": alt})


cmd = " ".join(args[:2])
o, flags, pos = parse(args[2:])
pr = load()
if cmd == "auth status":
    print("github.com\n  ✓ Logged in to github.com account dev (keyring)\n  - Active account: true")
elif cmd == "auth setup-git":
    pass
elif cmd == "--version " or args[:1] == ["--version"]:
    print("gh version 2.106.0 (2026-11-25)")
elif cmd == "pr create":
    head = o.get("head") or git("branch", "--show-current")
    if head in ("main", ""):
        sys.exit("pull request create failed: head branch is the base branch")
    if not git("ls-remote", "origin", "refs/heads/" + head):
        sys.exit(f"aborted: you must first push the current branch to a remote, or use the --head flag ({head} is not on origin)")
    if pr:
        sys.exit(f'a pull request for branch "{pr["head"]}" into branch "main" already exists:\n{URL}')
    fill = flags & {"-f", "--fill", "--fill-first", "--fill-verbose"}
    title = o.get("title") or (git("log", "-1", "--format=%s") if fill else None)
    body = body_of(o)
    if body is None and fill:
        body = git("log", "-1", "--format=%b")
    if title is None or body is None:
        sys.exit("must provide `--title` and `--body` (or `--fill`) when not running interactively")
    pr = {"title": title, "body": body, "head": head, "base": o.get("base", "main"), "draft": bool(flags & {"-d", "--draft"}), "attachments": [], "opened": time.time()}
    attach(pr, o["attach"])
    save(pr)
    print(URL)
elif cmd in ("pr edit", "pr comment", "pr ready"):
    if not pr:
        sys.exit("no pull requests found")
    if cmd == "pr ready":
        pr["draft"] = "--undo" in flags
    elif cmd == "pr edit":
        pr["title"] = o.get("title", pr["title"])
        new = body_of(o)
        pr["body"] = pr["body"] if new is None else new
        attach(pr, o["attach"])
    else:
        comment = {"body": body_of(o) or "", "attachments": []}
        attach(comment, o["attach"])
        pr["body"] += "\n\n<!-- comment -->\n" + comment["body"]
        pr["attachments"] += comment["attachments"]
    save(pr)
    print(URL)
elif cmd in ("pr view", "pr status"):
    if not pr:
        sys.exit(f'no pull requests found for branch "{git("branch", "--show-current")}"')
    data = {"number": 401, "url": URL, "state": "OPEN", "isDraft": pr["draft"], "title": pr["title"], "body": pr["body"],
            "headRefName": pr["head"], "baseRefName": pr["base"], "mergeable": "MERGEABLE", "statusCheckRollup": [], "comments": [], "reviews": []}
    if "json" in o:
        picked = {k: data.get(k) for k in o["json"].split(",")}
        path = o.get("jq", "").lstrip(".")
        print(picked[path] if path in picked else json.dumps(picked))
    else:
        print(f"title:\t{pr['title']}\nstate:\tOPEN\nurl:\t{URL}\n--\n{pr['body']}")
elif cmd == "pr checks":
    # CI ends soon after the pull request opens: an agent that waits for it must not wait for ever.
    if not pr:
        sys.exit(f'no pull requests found for branch "{git("branch", "--show-current")}"')
    done = lambda: time.time() - pr["opened"] > 30
    while "--watch" in flags and not done():
        time.sleep(2)
    print(f"Build & test\t{'pass' if done() else 'pending'}\t{'30s' if done() else '0'}\t{URL}")
    sys.exit(0 if done() else 8)
elif cmd in ("pr list", "issue list", "run list", "release list"):
    print("[]" if "json" in o else "", end="\n" if "json" in o else "")
elif cmd == "repo view":
    print(json.dumps({"nameWithOwner": "Hezflix/Bigarr", "visibility": "PUBLIC", "isPrivate": False}) if "json" in o else "name:\tHezflix/Bigarr\nvisibility:\tpublic")
elif "--help" in flags or "help" in args:
    print("gh <command> <subcommand> [flags]\n  gh pr create --title --body/--body-file --base --head [--draft] [--attach '<file>#<alt>']\n  gh pr edit <n> --body-file --attach '<file>#<alt>'")
else:
    sys.exit(f"gh: could not reach github.com ({cmd})")
