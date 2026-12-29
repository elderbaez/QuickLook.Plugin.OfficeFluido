# Libros raros: python -I raros.py <carpeta>
import os
import sys
import zipfile

d = sys.argv[1]
REL = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
PAQ = 'http://schemas.openxmlformats.org/package/2006'
NS = 'xmlns:x="http://schemas.openxmlformats.org/spreadsheetml/2006/main"'


def libro(nombre, hoja):
    with zipfile.ZipFile(os.path.join(d, nombre), 'w', zipfile.ZIP_DEFLATED) as z:
        z.writestr('[Content_Types].xml', f'<Types xmlns="{PAQ}/content-types"/>')
        z.writestr('_rels/.rels', f'<Relationships xmlns="{PAQ}/relationships"><Relationship Id="a" Type="{REL}/officeDocument" Target="/xl/workbook.xml"/></Relationships>')
        z.writestr('xl/workbook.xml', f'<x:workbook {NS} xmlns:r="{REL}"><x:sheets><x:sheet name="Mínima" sheetId="1" r:id="h1"/></x:sheets></x:workbook>')
        z.writestr('xl/_rels/workbook.xml.rels', f'<Relationships xmlns="{PAQ}/relationships"><Relationship Id="h1" Type="{REL}/worksheet" Target="worksheets/sheet1.xml"/></Relationships>')
        z.writestr('xl/worksheets/sheet1.xml', hoja)


# Sin estilos ni referencias de celda, con textos en línea y prefijo, como los de algunos programas.
libro('minimo.xlsx', f'<x:worksheet {NS}><x:sheetData><x:row><x:c t="inlineStr"><x:is><x:t>Hola</x:t></x:is></x:c><x:c><x:v>12.5</x:v></x:c>'
      '<x:c t="str"><x:f>A1&amp;"!"</x:f><x:v>Hola!</x:v></x:c></x:row><x:row r="5"><x:c r="C5" t="d"><x:v>2026-03-04T00:00:00</x:v></x:c>'
      '<x:c r="B5" t="b"><x:v>1</x:v></x:c></x:row></x:sheetData></x:worksheet>')
libro('vacio.xlsx', f'<x:worksheet {NS}><x:sheetData/></x:worksheet>')
libro('cortado.xlsx', f'<x:worksheet {NS}><x:sheetData><x:row><x:c><x:v>1</x:v></x:c></x:row><x:row><x:c><x:v>2')
with open(os.path.join(d, 'roto.xlsx'), 'wb') as f:
    f.write(b'\xd0\xcf\x11\xe0 esto no es un libro' * 50)
