"""Token comuni a telefono e PC: controlla i contrasti e genera i file dei due progetti.

Uso: python tools/design.py
Legge docs/design/tokens.json e docs/design/icons.json (icone Lucide), scrive:
  host/PulsantPC.App/Themes/{Tokens,Light,Dark,LightGlass,DarkGlass}.xaml
  android/.../ui/Tokens.kt e Icons.kt
"""
import json
import sys
from pathlib import Path

ROOT = Path(__file__).parent.parent
DESIGN = ROOT / "docs/design"
THEMES = ROOT / "host/PulsantPC.App/Themes"
ANDROID = ROOT / "android/app/src/main/java/com/cesa028/pulsantpc/ui"
NOTE = "Generato da tools/design.py: modifica docs/design/tokens.json, non questo file"

# (primo piano, sfondo, contrasto minimo). Il cursore ha anche la tacca bianca e la percentuale scritta: per il blu bastano 2,9.
TEXT = ("ink", "inkMuted", "primaryText", "success", "danger", "info")
PAIRS = [(ink, bg, 4.5) for bg in ("bg", "surface") for ink in TEXT]
PAIRS += [("ink", "raised", 4.5), ("inkMuted", "raised", 4.5), ("danger", "raised", 4.5), ("onPrimary", "primary", 4.5),
          ("primaryText", "primarySoft", 4.5), ("ink", "primarySoft", 4.5), ("warnInk", "warnBg", 4.5), ("ink", "warnBg", 4.5),
          ("primary", "surface", 3), ("primary", "track", 2.9), ("control", "surface", 3)]
# Superfici di vetro del PC, dal fondo in su: dietro la finestra può esserci tutto nero o tutto bianco.
GLASS_STACKS = {"side": ["side"], "page": ["page"], "card": ["page", "card"]}
GLASS_TEXT = {"side": ("ink", "inkMuted", "primaryText"), "page": ("ink", "inkMuted"), "card": ("ink", "inkMuted", "primaryText", "danger", "success")}


def rgb(color):
    return [int(color[-6:][i:i + 2], 16) for i in (0, 2, 4)]


def alpha(color):
    return int(color[1:3], 16) / 255 if len(color) == 9 else 1


def over(top, bottom):
    """Colore pieno che si vede quando `top`, traslucido, sta sopra `bottom`."""
    a = alpha(top)
    return "#" + "".join(f"{round(t * a + b * (1 - a)):02X}" for t, b in zip(rgb(top), rgb(bottom)))


def luminance(color):
    parts = [c / 255 for c in rgb(color)]
    r, g, b = (p / 12.92 if p <= 0.04045 else ((p + 0.055) / 1.055) ** 2.4 for p in parts)
    return 0.2126 * r + 0.7152 * g + 0.0722 * b


def contrast(a, b):
    high, low = sorted((luminance(a), luminance(b)), reverse=True)
    return (high + 0.05) / (low + 0.05)


def check(tokens):
    failed = 0

    def report(theme, what, value, minimum):
        nonlocal failed
        failed += value < minimum
        print(f"{'ok' if value >= minimum else 'NO'}  {('chiaro', 'scuro')[theme]:7}{what:42}{value:5.1f} (minimo {minimum})")

    for theme in (0, 1):
        colors = {name: pair[theme] for name, pair in tokens["color"].items()}
        glass = {name: pair[theme] for name, pair in tokens["glass"].items()}
        for ink, bg, minimum in PAIRS:
            report(theme, f"{ink} su {bg}", contrast(colors[ink], colors[bg]), minimum)
        for surface, layers in GLASS_STACKS.items():
            for behind in ("#000000", "#FFFFFF"):
                seen = behind
                for layer in layers:
                    seen = over(glass[layer], seen)
                for ink in GLASS_TEXT[surface]:
                    report(theme, f"{ink} su vetro {surface}, dietro {behind}", contrast(colors[ink], seen), 4.5)
        # Barra del telefono: dietro scorrono schede, testo e la barra blu del volume.
        for behind in ("bg", "surface", "ink", "primary"):
            seen = over(glass["bar"], colors[behind])
            for ink in ("inkMuted", "primaryText"):
                report(theme, f"{ink} sulla barra, dietro {behind}", contrast(colors[ink], seen), 4.5)
    return failed


def title(name):
    return name[0].upper() + name[1:]


def xaml(body):
    return (f'<!-- {NOTE} -->\n<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"\n'
            '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"\n'
            '                    xmlns:sys="clr-namespace:System;assembly=System.Runtime">\n' + "".join(f"    {line}\n" for line in body) + "</ResourceDictionary>\n")


def windows(tokens, icons):
    files = {}
    body = [f'<sys:Double x:Key="Font{title(k)}">{size}</sys:Double><sys:Double x:Key="Line{title(k)}">{line}</sys:Double>' for k, (size, line) in tokens["type"].items()]
    body += [f'<CornerRadius x:Key="Radius{title(k)}">{v}</CornerRadius>' for k, v in tokens["radius"].items()]
    body += [f'<Thickness x:Key="Space{title(k)}">{v}</Thickness>' for k, v in tokens["space"].items()]
    body += [f'<Duration x:Key="Motion{title(k)}">0:0:0.{v:03}</Duration>' for k, v in tokens["motion"].items()]
    body += [f'<Geometry x:Key="Icon{k}">{v}</Geometry>' for k, v in icons.items()]
    files["Tokens"] = xaml(body)

    def brush(key, color):
        return f'<SolidColorBrush x:Key="{key}" Color="{color}"/>'

    for theme, name in enumerate(("Light", "Dark")):
        c = {k: v[theme] for k, v in tokens["color"].items()}
        g = {k: v[theme] for k, v in tokens["glass"].items()}
        solid = [brush(title(k), v) for k, v in c.items()]
        solid += [brush("Scrim", g["scrim"]), brush("SideBg", c["surface"]), brush("PageBg", c["bg"]), brush("CardBg", c["surface"]),
                  brush("WindowBg", c["bg"]), brush("CardRim", c["line"]), brush("CardGlow", "Transparent"), brush("SideLine", c["line"])]
        files[name] = xaml(solid)
        rim = [f'<GradientStop Offset="{o}" Color="{g[k]}"/>' for o, k in ((0, "rimHigh"), (0.22, "rimLow"), (0.78, "rimLow"), (1, "rimEnd"))]
        files[name + "Glass"] = xaml([brush("WindowBg", "Transparent"), brush("SideBg", g["side"]), brush("PageBg", g["page"]), brush("CardBg", g["card"]),
                                      brush("CardGlow", g["glow"]),
                                      '<LinearGradientBrush x:Key="CardRim" StartPoint="0,0" EndPoint="1,1">' + "".join(rim) + "</LinearGradientBrush>"])
    for name, text in files.items():
        (THEMES / f"{name}.xaml").write_text(text, "utf-8")


def android(tokens, icons):
    def argb(color):
        return f"Color(0x{color[1:] if len(color) == 9 else 'FF' + color[1:]})"

    def group(name, values, unit, note):
        lines = "".join(f"    val {k} = {v}{unit}\n" for k, v in values.items())
        return f"/** {note} */\nobject {name} {{\n{lines}}}\n\n"

    names = list(tokens["color"]) + ["glass" + title(k) for k in tokens["glass"]]
    values = list(tokens["color"].values()) + list(tokens["glass"].values())
    text = f"// {NOTE}\npackage com.cesa028.pulsantpc.ui\n\nimport androidx.compose.ui.graphics.Color\nimport androidx.compose.ui.text.TextStyle\n"
    text += "import androidx.compose.ui.unit.dp\nimport androidx.compose.ui.unit.sp\n\n"
    text += group("Space", tokens["space"], ".dp", "Spazi, su griglia da 4.")
    text += group("Radius", tokens["radius"], ".dp", "Raggi degli angoli.")
    text += group("Sizes", tokens["size"], ".dp", "Misure dei componenti.")
    text += group("Motion", {k: v for k, v in tokens["motion"].items()}, "", "Durate delle animazioni in millisecondi.").replace("val ", "const val ")
    text += "/** Caratteri: dimensione e altezza della riga. */\nobject TypeScale {\n"
    text += "".join(f"    val {k} = TextStyle(fontSize = {s}.sp, lineHeight = {l}.sp)\n" for k, (s, l) in tokens["type"].items()) + "}\n\n"
    text += "class Palette(\n    val dark: Boolean,\n" + ",\n".join(f"    val {n}: Color" for n in names) + "\n)\n"
    for theme, name in enumerate(("Light", "Dark")):
        text += f"\nval {name}Palette = Palette(\n    dark = {'true' if theme else 'false'},\n" + ",\n".join(f"    {n} = {argb(v[theme])}" for n, v in zip(names, values)) + "\n)\n"
    (ANDROID / "Tokens.kt").write_text(text, "utf-8")

    text = f"// {NOTE}\npackage com.cesa028.pulsantpc.ui\n\n"
    text += "".join(f"import androidx.compose.ui.graphics.{n}\n" for n in ("Color", "SolidColor", "StrokeCap", "StrokeJoin", "vector.ImageVector", "vector.addPathNodes"))
    text += '''import androidx.compose.ui.unit.dp

/** Icone Lucide (licenza ISC), le stesse del programma per Windows. */
private fun lucide(name: String, path: String): ImageVector = ImageVector.Builder(name, 24.dp, 24.dp, 24f, 24f).addPath(
    addPathNodes(path), stroke = SolidColor(Color.Black), strokeLineWidth = 2f, strokeLineCap = StrokeCap.Round, strokeLineJoin = StrokeJoin.Round
).build()

object Lucide {
'''
    text += "".join(f'    val {k} by lazy {{ lucide("{k}", "{v}") }}\n' for k, v in icons.items()) + "}\n"
    (ANDROID / "Icons.kt").write_text(text, "utf-8")


if __name__ == "__main__":
    tokens = json.loads((DESIGN / "tokens.json").read_text("utf-8"))
    icons = json.loads((DESIGN / "icons.json").read_text("utf-8"))
    if check(tokens):
        sys.exit("Contrasti insufficienti: file non generati")
    windows(tokens, icons)
    android(tokens, icons)
