# python -I montar-graficos.py <carpeta de Excel> <carpeta nuestra> <salida>: parejas Excel | nuestro.
import sys
from PIL import Image, ImageDraw

excel, nuestro, salida = sys.argv[1:4]
NOMBRES = 'columnas apiladas porciento barras lineas marcas areas tarta anillo dispersion suave radial combinado negativos'.split()
W, H = 480, 293
for hoja in range(2):
    nombres = NOMBRES[hoja * 7:(hoja + 1) * 7]
    lienzo = Image.new('RGB', (W * 2 + 30, (H + 18) * len(nombres)), (255, 0, 255))
    for i, nombre in enumerate(nombres):
        y = i * (H + 18)
        ImageDraw.Draw(lienzo).text((5, y + 3), nombre + '   (izquierda Excel, derecha nuestro)', fill='white')
        for x, ruta in ((0, f'{excel}/{nombre}.png'), (W + 30, f'{nuestro}/{hoja * 7 + i + 1:02d}.png')):
            try:
                lienzo.paste(Image.open(ruta).convert('RGB').resize((W, H)), (x, y + 18))
            except OSError as e:
                print(e)
    lienzo.save(f'{salida}{hoja + 1}.png')
