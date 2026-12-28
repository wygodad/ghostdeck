#!/usr/bin/env python3
"""Hide comments that try to make readers run something.

Run by .github/workflows/comment-guard.yml for every new or edited comment in issues, pull
requests and discussions. When a comment by anyone but the maintainers matches one of the
rules below, it is hidden (minimized, never deleted) and one warning is added to the thread.

  * The comment text comes from the event file and is only ever matched against patterns.
    It never reaches a shell, and it is never printed: the logs of a public repository are public.
  * A hidden comment is one click away for everyone and can be shown again by a maintainer.
  * Only the standard library is used, so the job installs nothing.
"""
import json
import os
import re
import sys
import unicodedata
import urllib.request

TRUSTED = {"OWNER", "MEMBER", "COLLABORATOR"}
MARKER = "<!-- ghostdeck-comment-guard -->"

# ---------------------------------------------------------------------------------- rules

FETCH = (r"(?:\b(?:irm|iwr|curl|wget)\b|\binvoke-(?:restmethod|webrequest)\b|\bstart-bitstransfer\b"
         r"|\bdownload(?:string|file|data)\b|\bnet\.webclient\b)")
EXECUTE = (r"(?:\biex\b|\binvoke-expression\b|\[scriptblock\]::create|\bstart-process\b|\binvoke-item\b"
           r"|\|\s*(?:sudo\s+)?(?:ba|z|da)?sh\b|\|\s*(?:powershell|pwsh|cmd)\b)")
SHELL = r"(?:powershell|pwsh|terminal|command prompt|cmd(?:\.exe)?|win(?:dows)?(?:\s*key)?\s*\+\s*[rx])"
PROGRAM = r"(?:exe|msi|msix|appx|scr|bat|cmd|ps1|vbs|js|hta|jar|dll|sys|iso|img)"
ARCHIVE = r"(?:zip|rar|7z|cab|gz)"

# Files served by GitHub from this repository, and MSI's and Microsoft's own sites.
SAFE_LINK = re.compile(
    r"https?://(?:github\.com/(?:wygodad/ghostdeck/|user-attachments/files/)"
    r"|raw\.githubusercontent\.com/wygodad/ghostdeck/"
    r"|(?:[\w-]+\.)*(?:msi|microsoft)\.com/)", re.I)

RULES = [
    ("a command that downloads something and runs it",
     re.compile(rf"{EXECUTE}.{{0,400}}?{FETCH}|{FETCH}.{{0,400}}?{EXECUTE}", re.I | re.S)),
    ("a command that hides what it runs",
     re.compile(r"\b(?:powershell|pwsh)(?:\.exe)?\b[^\n]{0,200}\s-e(?:nc|ncodedcommand|c)?\s+[a-z0-9+/=]{16,}"
                r"|\bfrombase64string\b"
                r"|\bmshta(?:\.exe)?\b\s+\S*(?:https?:|javascript:|vbscript:)"
                r"|\bcertutil(?:\.exe)?\b[^\n]{0,80}-(?:urlcache|decode)\b"
                r"|\bbitsadmin(?:\.exe)?\b[^\n]{0,80}/transfer\b"
                r"|\bregsvr32(?:\.exe)?\b[^\n]{0,80}/i:\s*https?:"
                r"|\bmsiexec(?:\.exe)?\b[^\n]{0,80}\s/(?:i|package)\s+\"?https?:", re.I)),
    ("instructions to open a command window and paste something into it",
     re.compile(rf"\b(?:open|launch|start|run|press)\b[^\n]{{0,60}}{SHELL}.{{0,160}}?"
                r"\bpaste\s+(?:this|these|it|in|the\s+(?:following|command|line|code|script)|following|below)\b",
                re.I | re.S)),
    ("an archive that needs a password",
     re.compile(rf"\.{ARCHIVE}\b.{{0,200}}?\bpass(?:word|code)?\s*(?:is\b|[:=\-])"
                rf"|\bpass(?:word|code)?\s*(?:is\b|[:=\-]).{{0,200}}?\.{ARCHIVE}\b", re.I | re.S)),
]
LINK = re.compile(r"https?://[^\s<>()\[\]\"'`]+", re.I)
FILE_LINK = re.compile(rf"\.(?:{PROGRAM}|{ARCHIVE})(?:[?#].*)?$", re.I)


def normalize(text):
    """Undo the cheap tricks that split a word without changing what the command does."""
    text = unicodedata.normalize("NFKC", text or "")
    text = "".join(c for c in text if unicodedata.category(c) != "Cf")
    text = re.sub(r"(?<=\w)[`^](?=\w)", "", text)                  # i`e`x, p^owershell
    return re.sub(r"(['\"])\s*\+\s*(['\"])", "", text)             # "i"+"ex"


def check(text):
    """The reasons to hide this text, in plain words; an empty list means leave it alone."""
    text = normalize(text)
    found = [name for name, pattern in RULES if pattern.search(text)]
    for url in LINK.findall(text):
        path = url.split("://", 1)[1]
        if "/" in path and FILE_LINK.search(path.rstrip(".,;:!*_")) and not SAFE_LINK.match(url):
            found.append("a link to a program or an archive outside this project")
            break
    return found


# ------------------------------------------------------------------------------- warning

def warning(author, reasons, owner):
    return f"""{MARKER}
**Please do not follow the hidden comment by `{author}`.**

It contained {reasons[0]}, so an automatic check hid it. @{owner} will look at it.

- Only @{owner} speaks for this project. If anyone else tells you to paste a command or download a file, do not do it.
- If you already ran it, treat the laptop as compromised: disconnect it from the network, scan it, and change your passwords from another device.
- If this is your comment and it was hidden by mistake, nothing is lost: @{owner} can show it again.
"""


# -------------------------------------------------------------------------------- GitHub

def graphql(query, **variables):
    request = urllib.request.Request(
        os.environ.get("GITHUB_GRAPHQL_URL", "https://api.github.com/graphql"),
        data=json.dumps({"query": query, "variables": variables}).encode(),
        headers={"Authorization": "Bearer " + os.environ["GH_TOKEN"], "Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=30) as response:
        answer = json.load(response)
    if answer.get("errors"):
        raise RuntimeError("; ".join(e.get("message", "?") for e in answer["errors"]))
    return answer["data"]


HIDE = """mutation($id:ID!){ minimizeComment(input:{subjectId:$id, classifier:SPAM}){
  minimizedComment{ isMinimized } } }"""
THREAD = """query($id:ID!){ node(id:$id){
  ... on Issue{ comments(last:100){ nodes{ body viewerDidAuthor } } }
  ... on PullRequest{ comments(last:100){ nodes{ body viewerDidAuthor } } }
  ... on Discussion{ comments(last:100){ nodes{ body viewerDidAuthor } } } } }"""
WARN_ISSUE = "mutation($id:ID!,$body:String!){ addComment(input:{subjectId:$id, body:$body}){ clientMutationId } }"
WARN_DISCUSSION = """mutation($id:ID!,$body:String!){
  addDiscussionComment(input:{discussionId:$id, body:$body}){ clientMutationId } }"""
ONE_COMMENT = """query($id:ID!){ node(id:$id){ ... on IssueComment{
  id body author{ login } issue{ id } } } }"""


def handle(comment_id, author, body, thread_id, is_discussion, api=graphql):
    reasons = check(body)
    if not reasons:
        print("nothing to hide")
        return False
    # Hide first: if anything after this fails, the comment is already out of sight.
    if not api(HIDE, id=comment_id)["minimizeComment"]["minimizedComment"]["isMinimized"]:
        raise RuntimeError("GitHub did not hide the comment")
    print("hidden: " + "; ".join(reasons))
    seen = api(THREAD, id=thread_id)["node"]["comments"]["nodes"]
    if any(c["viewerDidAuthor"] and MARKER in c["body"] for c in seen):
        print("the thread already has the warning")
        return True
    owner = os.environ["GITHUB_REPOSITORY"].split("/")[0]
    api(WARN_DISCUSSION if is_discussion else WARN_ISSUE, id=thread_id, body=warning(author, reasons, owner))
    print("warning added")
    return True


def main():
    with open(os.environ["GITHUB_EVENT_PATH"], encoding="utf-8") as f:
        event = json.load(f)

    if "comment" not in event:
        # Started by hand on one comment. The author is not looked at, so a maintainer can try
        # the whole path on a harmless comment of their own.
        node = graphql(ONE_COMMENT, id=event["inputs"]["comment_node_id"].strip())["node"]
        handle(node["id"], (node["author"] or {}).get("login", "ghost"), node["body"], node["issue"]["id"], False)
        return

    comment = event["comment"]
    if comment["author_association"] in TRUSTED or (comment["user"] or {}).get("type") == "Bot":
        print("a maintainer or a bot, not checked")
        return
    thread = event.get("discussion") or event["issue"]
    handle(comment["node_id"], (comment["user"] or {}).get("login", "ghost"), comment["body"],
           thread["node_id"], "discussion" in event)


if __name__ == "__main__":
    sys.exit(main())
