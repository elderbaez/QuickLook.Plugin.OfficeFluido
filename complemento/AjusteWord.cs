using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace QuickLook.Plugin.OfficeFluido
{
    /// <summary>
    /// F-Office deja fuera un gráfico entero por detalles que Word admite sin más. Aquí se hace una
    /// copia temporal del documento con esos detalles escritos como él los entiende:
    /// marcadores sin relleno o con el contorno sin grosor; en los de dispersión, las X guardadas como
    /// texto, las filas vacías y un eje que cruza en un valor fijo.
    /// </summary>
    internal static class AjusteWord
    {
        private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
        private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private static readonly Regex Grafico = new Regex(@"^word/charts/chart\d*\.xml$", RegexOptions.IgnoreCase);
        private const long Maximo = 16 << 20; // por gráfico, ya descomprimido

        /// <summary>
        /// La copia arreglada, en una carpeta temporal y con el mismo nombre (hay campos que lo enseñan),
        /// o null si no hace falta o no se puede.
        /// </summary>
        public static string Copia(string ruta)
        {
            string x = Path.GetExtension(ruta).ToLowerInvariant();
            if (x != ".docx" && x != ".docm" && x != ".dotx" && x != ".dotm")
                return null;
            string carpeta = null;
            try
            {
                using (var origen = new FileStream(ruta, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var zip = new ZipArchive(origen, ZipArchiveMode.Read))
                {
                    var nuevos = new Dictionary<string, XDocument>();
                    foreach (ZipArchiveEntry e in zip.Entries)
                    {
                        if (!Grafico.IsMatch(e.FullName) || e.Length > Maximo)
                            continue;
                        XDocument d;
                        using (Stream s = e.Open())
                            d = XDocument.Load(s, LoadOptions.PreserveWhitespace);
                        if (Arreglar(d))
                            nuevos[e.FullName] = d;
                    }
                    if (nuevos.Count == 0)
                        return null;
                    carpeta = Path.Combine(Path.GetTempPath(), "OfficeFluido-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(carpeta);
                    string copia = Path.Combine(carpeta, Path.GetFileName(ruta));
                    using (var destino = new FileStream(copia, FileMode.CreateNew))
                    using (var salida = new ZipArchive(destino, ZipArchiveMode.Create))
                        foreach (ZipArchiveEntry e in zip.Entries)
                            using (Stream s = salida.CreateEntry(e.FullName, CompressionLevel.Fastest).Open())
                            {
                                XDocument d;
                                if (nuevos.TryGetValue(e.FullName, out d))
                                    d.Save(s, SaveOptions.DisableFormatting);
                                else
                                    using (Stream o = e.Open())
                                        o.CopyTo(s);
                            }
                    return copia;
                }
            }
            catch (Exception) // documento raro, sin sitio en el disco...: se abre tal cual
            {
                Borrar(carpeta == null ? null : Path.Combine(carpeta, Path.GetFileName(ruta)));
                return null;
            }
        }

        public static void Borrar(string copia)
        {
            if (copia == null)
                return;
            try { Directory.Delete(Path.GetDirectoryName(copia), true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static bool Arreglar(XDocument d)
        {
            bool cambia = false;
            foreach (XElement marcador in d.Descendants(C + "ser").Elements(C + "marker").ToList())
                cambia |= Marcador(marcador.Element(C + "spPr"));

            var dispersiones = d.Descendants(C + "scatterChart").ToList();
            if (dispersiones.Count == 0)
                return cambia;
            foreach (XElement serie in dispersiones.Elements(C + "ser").ToList())
                cambia |= Serie(serie);
            foreach (XElement cruce in d.Descendants(C + "valAx").Elements(C + "crossesAt").ToList())
            {
                cruce.ReplaceWith(new XElement(C + "crosses", new XAttribute("val", "autoZero")));
                cambia = true;
            }
            return cambia;
        }

        private static XElement Transparente()
        {
            return new XElement(A + "solidFill", new XElement(A + "srgbClr", new XAttribute("val", "FFFFFF"),
                new XElement(A + "alpha", new XAttribute("val", "0"))));
        }

        private static bool Marcador(XElement forma)
        {
            if (forma == null)
                return false;
            bool cambia = false;
            XElement vacio = forma.Element(A + "noFill");
            if (vacio != null)
            {
                vacio.ReplaceWith(Transparente());
                cambia = true;
            }
            XElement linea = forma.Element(A + "ln");
            if (linea == null)
                return cambia;
            vacio = linea.Element(A + "noFill");
            if (vacio != null)
            {
                vacio.ReplaceWith(Transparente());
                cambia = true;
            }
            if (linea.Attribute("w") == null)
            {
                linea.SetAttributeValue("w", 9525);
                cambia = true;
            }
            return cambia;
        }

        private static XElement Cache(XElement datos)
        {
            return datos == null ? null : datos.Descendants().FirstOrDefault(e =>
                e.Name == C + "numCache" || e.Name == C + "strCache" || e.Name == C + "numLit" || e.Name == C + "strLit");
        }

        private static Dictionary<int, XElement> Puntos(XElement cache)
        {
            var r = new Dictionary<int, XElement>();
            foreach (XElement p in cache.Elements(C + "pt"))
                r[(int)p.Attribute("idx")] = p;
            return r;
        }

        private static bool Serie(XElement serie)
        {
            XElement x = serie.Element(C + "xVal"), y = serie.Element(C + "yVal");
            XElement cx = Cache(x), cy = Cache(y);
            if (cy == null || (x != null && cx == null))
                return false;
            bool cambia = false;

            // Con texto en las X, Excel numera los puntos 1, 2, 3...
            if (cx != null && (cx.Name == C + "strCache" || cx.Name == C + "strLit"))
            {
                foreach (XElement p in cx.Elements(C + "pt"))
                    p.SetElementValue(C + "v", (int)p.Attribute("idx") + 1);
                if (cx.Name == C + "strCache")
                    cx.Parent.Name = C + "numRef";
                cx.Name = cx.Name == C + "strCache" ? C + "numCache" : C + "numLit";
                cambia = true;
            }

            // Las filas sin dato se quitan: quedan solo los puntos completos.
            Dictionary<int, XElement> py = Puntos(cy), px = cx == null ? null : Puntos(cx);
            XElement cuenta = cy.Element(C + "ptCount");
            if (cuenta == null || (cx != null && cx.Element(C + "ptCount") == null))
                return cambia;
            List<int> quedan = py.Keys.Where(i => px == null || px.ContainsKey(i)).OrderBy(i => i).ToList();
            if (quedan.Count == 0 || (quedan.Count == (int)cuenta.Attribute("val")
                && (cx == null || quedan.Count == (int)cx.Element(C + "ptCount").Attribute("val"))))
                return cambia;
            foreach (XElement cache in new[] { cx, cy }.Where(c => c != null))
            {
                Dictionary<int, XElement> puntos = cache == cy ? py : px;
                cache.Elements(C + "pt").Remove();
                XElement total = cache.Element(C + "ptCount");
                total.SetAttributeValue("val", quedan.Count);
                var lista = quedan.Select((viejo, nuevo) =>
                {
                    XElement p = puntos[viejo];
                    p.SetAttributeValue("idx", nuevo);
                    return p;
                }).ToArray();
                total.AddAfterSelf(lista.Cast<object>().ToArray());
            }
            return true;
        }
    }
}
