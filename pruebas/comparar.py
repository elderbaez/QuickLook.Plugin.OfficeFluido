# Compara las páginas de cada motor con las de Office. Uso: python -I comparar.py <carpeta>
# Espera <carpeta>/<motor>/<documento>/<n>.png, con "ref" como motor de referencia.
import sys
from pathlib import Path
import numpy as np
from PIL import Image


def gris(ruta, tam=None):
    im = Image.open(ruta).convert("L")
    if tam and im.size != tam:
        im = im.resize(tam, Image.LANCZOS)
    return np.asarray(im, dtype=np.float64)


def media(a, n=8):
    s = np.pad(a, ((1, 0), (1, 0))).cumsum(0).cumsum(1)
    return (s[n:, n:] - s[:-n, n:] - s[n:, :-n] + s[:-n, :-n]) / (n * n)


def ssim(a, b):
    ma, mb = media(a), media(b)
    va, vb = media(a * a) - ma * ma, media(b * b) - mb * mb
    cov = media(a * b) - ma * mb
    m = ((2 * ma * mb + 6.5025) * (2 * cov + 58.5225)) / ((ma**2 + mb**2 + 6.5025) * (va + vb + 58.5225))
    # Solo cuentan las zonas con tinta en alguna de las dos: el papel en blanco infla la nota.
    tinta = (va > 1) | (vb > 1) | (np.abs(ma - mb) > 2)
    return m.mean(), (m[tinta].mean() if tinta.any() else 1.0)


raiz = Path(sys.argv[1])
ref = raiz / "ref"
print(f"{'motor':<11}{'documento':<20}{'hojas':>9}{'comun':>8}{'tinta':>8}{'penal.':>8}  por hoja (tinta)")
for motor in sorted(p for p in raiz.iterdir() if p.is_dir() and p.name != "ref"):
    for doc in sorted(p for p in ref.iterdir() if p.is_dir()):
        r = sorted(doc.glob("*.png"), key=lambda p: int(p.stem))
        m = sorted((motor / doc.name).glob("*.png"), key=lambda p: int(p.stem))
        if not m:
            continue
        notas = []
        for x, y in zip(r, m):
            a = gris(x)
            notas.append(ssim(a, gris(y, (a.shape[1], a.shape[0]))))
        c = np.mean([n[0] for n in notas])
        t = np.mean([n[1] for n in notas])
        p = sum(n[0] for n in notas) / max(len(r), len(m))
        print(f"{motor.name:<11}{doc.name:<20}{f'{len(m)}/{len(r)}':>9}{c:8.3f}{t:8.3f}{p:8.3f}  "
              + " ".join(f"{n[1]:.2f}" for n in notas))
