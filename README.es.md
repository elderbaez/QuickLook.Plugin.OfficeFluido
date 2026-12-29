# Office fluido para QuickLook

[English](README.md)

Vista previa rápida y fiel de documentos de Word (`.docx`, `.docm`, `.dotx`, `.dotm`, `.doc`), presentaciones de PowerPoint (`.pptx`, `.pptm`, `.ppsx`, `.ppsm`, `.potx`, `.potm`) y hojas de Excel (`.xlsx`, `.xlsm`, `.xltx`, `.xltm`) en [QuickLook](https://github.com/QL-Win/QuickLook).

- [F-Office](https://github.com/f-hq/f-office) 0.13.2 (MIT) maqueta el documento y lo deja como PDF en memoria.
- [office2pdf](https://crates.io/crates/office2pdf) 0.12.1 hace lo mismo con las presentaciones.
- [Cota PDF](https://github.com/robexe7/cotapdf) lo pinta, con el mismo visor que `QuickLook.Plugin.CotaPdf`.
- Lo que el motor no abra (con contraseña, dañado) pasa al visor de Office que ya hubiera. `.ppt`, `.xls` y `.xlsb` no se tocan.
- Excel se lee y se dibuja con código propio (`Libro.cs`, `Estilos.cs`, `Formato.cs`, `Regla.cs`, `Cuadricula.cs`, `VisorLibro.cs`): celdas, no hojas de papel. Enseña los resultados guardados, sin calcular, y las primeras filas antes de acabar de leer.

No usa la red ni necesita Office. Solo Windows x64.

## Seleccionar y copiar

En Word, PowerPoint y PDF: arrastrar sobre el texto lo selecciona (fuera del texto, mueve la hoja); doble clic, la palabra; triple, la línea; Ctrl+A, todo; Ctrl+C o el botón derecho, copiar. En Excel se copian celdas.

Antes de convertir un Word se arreglan, en una copia temporal, detalles de los gráficos por los que F-Office los descartaba (`AjusteWord.cs`). Los comentarios y las marcas de cambios no se muestran. Siguen sin dibujarse los tipos de gráfico de Office 2016 (cascada, embudo...) y los de dispersión con dos ejes verticales.

## Límites conocidos

- F-Office es un proyecto muy joven: la versión está fijada y conviene volver a medir antes de cambiarla.
- En los `.doc` antiguos algún título puede quedar en otra hoja.
- Tarda unos 23 ms por hoja; un documento de 243 hojas, unos 6 s (con la ventana ya abierta).
- Las fuentes instaladas con QuickLook abierto no se ven hasta reiniciarlo.

PowerPoint:

- Se ven las diapositivas, incluidas las ocultas; sin animaciones, transiciones, vídeo ni notas.
- Algunas formas poco comunes (el corazón, por ejemplo) salen como rectángulos, algunas sombras no se dibujan y el texto de ciertas formas puede partir las líneas de otro modo.

Excel:

- Se dibujan los gráficos de columnas, barras, líneas, áreas, circulares, de anillo, dispersión, radiales y combinados (los 3D, en plano). Los de cascada, mapa de árbol, histograma, superficie y similares quedan como un recuadro. Un gráfico sin datos guardados solo se rellena si los toma de su propia hoja.
- El formato condicional con fórmulas entiende operadores, referencias a la propia hoja y las funciones habituales (`Y`, `O`, `SI`, `CONTAR.SI`, `HOY`, `RESIDUO`, `HALLAR`…). Con nombres definidos, otras hojas u otras funciones, la regla no se aplica. Los iconos son aproximados.
- No se dibujan los SVG; de las formas, solo rectángulos, elipses, rectángulos redondeados y líneas (las demás salen como rectángulos).
- Los estilos de tabla de fábrica se imitan por familias; los propios del libro se leen del fichero.

## Compilar

`compilar.ps1` (Rust GNU y QuickLook instalado) deja el paquete en `salida\`. `licencias.ps1` rehace `THIRD-PARTY.txt`.

`nativo\windows-link*` y `nativo\.cargo\config.toml` evitan `raw-dylib`, que con Rust GNU pide un ensamblador que Rust no trae. office2pdf necesita además un GCC de MinGW-w64 (la ruta está en `config.toml`).

## Comparar motores

En `pruebas\`: `generar.ps1` crea los documentos y sus PDF con el Office instalado, `medir.ps1` los convierte con cada motor de `motores\` y `python -I comparar.py resultado` da las notas.

Excel: `generar-excel.ps1` y `raros.py` crean los libros; `BancoExcel.cs` compara los formatos de número con lo que enseña Excel (781 de 782), los colores de las reglas (`generar-graficos.ps1`; 140 de 140 celdas) y los gráficos, que `montar-graficos.py` pone al lado de los de Excel; también mide cualquier visor.

PowerPoint: `generar-pptx.ps1` crea la presentación y sus imágenes, `diapositivas.ps1` pinta las nuestras y `montar-pptx.py` las pone una al lado de la otra.

Licencia: GPL-3.0. Ver `THIRD-PARTY.txt`.