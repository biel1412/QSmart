#!/usr/bin/env python3
"""Gera src/QSmart.UI/wwwroot/talent/escudo.css.

O Smart Talent (antigo insiTalent) usa nomes de classe que o QSmart também usa (.cartao, .btn, .chip…).
Este script lê o qsmart.css e, para cada regra que poderia acertar um elemento do Smart Talent,
escreve a mesma regra "desfeita" (propriedades = revert) valendo só dentro de .tl.
Roda na publicação (GitHub Actions), então fica sempre em dia com o qsmart.css.
"""
import re, pathlib
raiz = pathlib.Path(__file__).resolve().parent.parent
ui = raiz / "src/QSmart.UI"
css = (ui / "wwwroot/css/qsmart.css").read_text(encoding="utf-8")
css = re.sub(r"/\*.*?\*/", "", css, flags=re.S)

# palavras que aparecem nas telas do Smart Talent (classes estáticas e dinâmicas)
fichas = set()
for f in (ui / "Talent").glob("*.razor"):
    fichas |= set(re.findall(r"[A-Za-z][A-Za-z0-9_-]*", f.read_text(encoding="utf-8")))

def bloco(s, i):
    n = 0
    for j in range(i, len(s)):
        if s[j] == "{": n += 1
        elif s[j] == "}":
            n -= 1
            if n == 0: return j
    raise ValueError("chave sem par")

RAIZ = r"^((?:html)?(?:\[[^\]]+\])+|html)\s+(.*)$"   # html[data-festa=...] .x  ou  [data-tema=...] .x

def pode_acertar(sel):
    sel = sel.strip()
    m = re.match(RAIZ, sel)
    if m: sel = m.group(2)                      # o que vem depois do <html> é o que pode acertar o Smart Talent
    if re.search(r"(^|[\s>+~,])(html|body|:root)\b", sel): return False
    if "::-webkit-scrollbar" in sel: return False
    classes = re.findall(r"\.([A-Za-z_][A-Za-z0-9_-]*)", sel)
    ids = re.findall(r"#([A-Za-z_][A-Za-z0-9_-]*)", sel)
    if ids: return False
    if sel.strip() in ("*", "*::before", "*::after"): return False
    return all(c in fichas for c in classes)

def proteger(sel):
    s = sel.strip()
    # regras ligadas ao tema do QSmart no <html> ([data-tema=...] .x): o escudo entra depois do primeiro pedaço
    m = re.match(RAIZ, s)
    if m: return f"{m.group(1)} :where(.tl) {m.group(2)}"
    return f":where(.tl) {s}"

def props(corpo):
    nomes = []
    for d in corpo.split(";"):
        if ":" in d:
            n = d.split(":", 1)[0].strip()
            if re.fullmatch(r"-{0,2}[A-Za-z][A-Za-z0-9-]*", n) and n not in nomes: nomes.append(n)
    return nomes

def processar(s):
    out, i = [], 0
    while i < len(s):
        j = s.find("{", i)
        if j < 0: break
        cab = s[i:j].strip(); fim = bloco(s, j); corpo = s[j + 1:fim]; i = fim + 1
        if cab.startswith("@media") or cab.startswith("@supports"):
            dentro = processar(corpo)
            if dentro: out.append(f"{cab} {{\n{dentro}\n}}")
        elif cab.startswith("@"):
            continue
        else:
            sels = [proteger(x) for x in cab.split(",") if x.strip() and pode_acertar(x)]
            ps = props(corpo)
            if sels and ps:
                out.append(", ".join(sels) + " { " + " ".join(f"{p}: revert;" for p in ps) + " }")
    return "\n".join(out)

saida = processar(css)
(ui / "wwwroot/talent/escudo.css").write_text(
    "/* Gerado por tools/talent-escudo.py: desfaz, dentro do Smart Talent (.tl), as regras do QSmart com nomes iguais. Não editar à mão. */\n"
    + saida + "\n", encoding="utf-8")
print(f"escudo.css: {saida.count('{') - saida.count('@media')} regras")
