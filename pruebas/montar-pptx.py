# python -I montar-pptx.py <referencia> <nuestro> <nombre> <n> <salida.png>: parejas PowerPoint | nuestro.
import sys
from PIL import Image
ref, mio, nombre, n, salida = sys.argv[1:6]
lienzo = Image.new('RGB', (970, int(n) * 278), (255, 0, 255))
for i in range(int(n)):
    for x, ruta in ((0, f'{ref}/{i + 1}.png'), (490, f'{mio}/{nombre}_{i + 1}.png')):
        lienzo.paste(Image.open(ruta).convert('RGB').resize((480, 270)), (x, i * 278))
lienzo.save(salida)
