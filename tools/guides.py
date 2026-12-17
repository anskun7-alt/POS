"""Makes the printable guides (docs/*.pdf) from docs/guide/*.md. Needs Python and Microsoft Edge, nothing else.

    python tools/guides.py
"""
import html, pathlib, re, shutil, subprocess, tempfile, time

ROOT = pathlib.Path(__file__).resolve().parent.parent
DOCS, GUIDE = ROOT / "docs", ROOT / "docs" / "guide"
EDGE = next(p for p in map(pathlib.Path, [r"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", r"C:\Program Files\Microsoft\Edge\Application\msedge.exe"]) if p.exists())

CSS = """
@page { size: A4; margin: 16mm 16mm 15mm }
body { font: 10.5pt/1.5 'Segoe UI', sans-serif; color: #17212B; margin: 0 }
h1 { font-size: 21pt; font-weight: 600; margin: 0 0 8pt; color: #155E9C }
h2 { font-size: 13pt; font-weight: 600; margin: 15pt 0 4pt; break-after: avoid }
p { margin: 0 0 6pt } ul, ol { margin: 0 0 7pt; padding-left: 18pt } li { margin: 0 0 3pt }
code { font: 600 9pt 'Segoe UI'; background: #E9EEF3; border: 1px solid #CAD2DB; border-bottom-width: 2px; border-radius: 4px; padding: 0 5pt; white-space: nowrap }
table { border-collapse: collapse; width: 100%; margin: 3pt 0 9pt } tr { break-inside: avoid }
th { text-align: left; font-weight: 600; color: #5D6975; font-size: 9pt } th, td { border-bottom: 1px solid #DDE3E9; padding: 4pt 8pt 4pt 0; vertical-align: top } td:first-child { width: 34% }
blockquote { margin: 7pt 0; padding: 7pt 11pt; background: #FFF8E5; border-left: 4px solid #E0A800; break-inside: avoid } blockquote p { margin: 0 }
figure { margin: 8pt 0 11pt; break-inside: avoid } img.shot { width: 100%; border: 1px solid #CAD2DB; border-radius: 6px } figcaption { color: #5D6975; font-size: 9pt }
section { break-before: page } section:first-of-type { break-before: auto }
.cover { height: 250mm; display: flex; flex-direction: column; justify-content: center; break-after: page } .cover img { width: 92px } .cover h1 { font-size: 36pt; margin: 18pt 0 2pt } .cover p { font-size: 13pt; color: #5D6975 }
.cover ol { margin-top: 22pt; font-size: 12pt; line-height: 1.8 }
"""


def words(s):
    s = html.escape(s, quote=False)
    return re.sub(r"`(.+?)`", r"<code>\1</code>", re.sub(r"\*\*(.+?)\*\*", r"<b>\1</b>", s))


def body(md):
    out, kind = [], None

    def close():
        nonlocal kind
        if kind:
            out.append(f"</{kind}>")
        kind = None

    for line in map(str.strip, md.splitlines()):
        want = "ul" if line.startswith("- ") else "ol" if re.match(r"\d+\. ", line) else "table" if line.startswith("|") else None
        if want != kind:
            close()
        if not line:
            continue
        if want in ("ul", "ol"):
            if kind is None:
                out.append(f"<{want}>")
            out.append(f"<li>{words(line.split(' ', 1)[1])}</li>")
        elif want == "table":
            cells = [c.strip() for c in line.strip("|").split("|")]
            if all(set(c) <= set("-:") for c in cells):
                continue
            if kind is None:
                out.append("<table>")
            cell = "th" if kind is None else "td"
            out.append("<tr>" + "".join(f"<{cell}>{words(c)}</{cell}>" for c in cells) + "</tr>")
        elif m := re.match(r"!\[(.*)\]\((.*)\)", line):
            out.append(f'<figure><img class="shot" src="{(GUIDE / m[2]).resolve().as_uri()}"><figcaption>{words(m[1])}</figcaption></figure>')
        elif line.startswith("## "):
            out.append(f"<h2>{words(line[3:])}</h2>")
        elif line.startswith("# "):
            out.append(f"<h1>{words(line[2:])}</h1>")
        elif line.startswith("> "):
            out.append(f"<blockquote><p>{words(line[2:])}</p></blockquote>")
        else:
            out.append(f"<p>{words(line)}</p>")
        kind = want
    close()
    return "\n".join(out)


def make(name, files, cover=""):
    page = f"<!doctype html><meta charset=utf-8><title>{name}</title><style>{CSS}</style>{cover}" + "".join(f"<section>{body(f.read_text('utf-8'))}</section>" for f in files)
    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as t:
        src = pathlib.Path(t) / "guide.html"
        out = pathlib.Path(t) / "guide.pdf"
        src.write_text(page, "utf-8")
        subprocess.run([EDGE, "--headless=new", "--disable-gpu", f"--user-data-dir={t}\\edge", "--no-pdf-header-footer", f"--print-to-pdf={out}", src.as_uri()], check=True, stderr=subprocess.DEVNULL)
        # Edge comes back before the file is there.
        for _ in range(120):
            if out.exists() and out.read_bytes().rstrip().endswith(b"%%EOF"):
                break
            time.sleep(0.5)
        else:
            raise SystemExit(f"Edge did not make {name}.pdf")
        shutil.copyfile(out, DOCS / f"{name}.pdf")
    print(DOCS / (name + ".pdf"))


if __name__ == "__main__":
    all_ = sorted(GUIDE.glob("*.md"))
    titles = "".join(f"<li>{words(f.read_text('utf-8').splitlines()[0][2:])}</li>" for f in all_)
    make("CornerTill guide", all_, f'<div class="cover"><img src="{(DOCS / "icon.png").as_uri()}"><h1>CornerTill</h1><p>The guide for cashiers and managers</p><ol>{titles}</ol></div>')
    make("Scanner guide", [f for f in all_ if "scanner" in f.name])
    make("Keys", [f for f in all_ if "keys" in f.name])
