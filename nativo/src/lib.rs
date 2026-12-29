//! Interfaz C mínima entre el complemento de QuickLook (.NET), F-Office (Word),
//! office2pdf (PowerPoint) y el motor de Cota PDF. Todas las funciones se pueden llamar desde varios hilos a la vez.

use std::panic::{AssertUnwindSafe, catch_unwind};
use std::sync::atomic::{AtomicUsize, Ordering::Relaxed};
use std::path::{Path, PathBuf};
use std::sync::{Arc, Mutex, MutexGuard, OnceLock};

use f_office::FontDatabase;
use motor::render::{self, DisplayList};
use motor::{Document, Page};
use office2pdf::config::{ConvertOptions, Format};

/// Memoria máxima de las hojas ya interpretadas (siempre queda la última).
const MAX_BYTES: usize = 512 << 20;
const MAX_HOJAS: usize = 24;
const LADO: u32 = 256;

struct Hoja {
    page: Arc<Page>,
    list: DisplayList,
}

/// Hueco de una hoja: si dos hilos la piden a la vez, solo uno la interpreta.
type Hueco = Arc<OnceLock<Option<Hoja>>>;

pub struct Doc {
    doc: Document,
    /// De la menos a la más reciente.
    hojas: Mutex<Vec<(usize, Hueco)>>,
}

fn coger<T>(m: &Mutex<T>) -> MutexGuard<'_, T> {
    m.lock().unwrap_or_else(|e| e.into_inner())
}

fn seguro<T>(defecto: T, f: impl FnOnce() -> T) -> T {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or(defecto)
}

fn bytes(h: &Hueco) -> usize {
    h.get().and_then(|h| h.as_ref()).map_or(0, |h| h.list.memory_bytes())
}

impl Doc {
    /// La hoja `n` interpretada. Con `guardar` = false (miniaturas) no se queda
    /// en memoria ni echa a las que se están viendo.
    fn hoja(&self, n: usize, guardar: bool) -> Hueco {
        let hueco = {
            let mut v = coger(&self.hojas);
            match v.iter().position(|h| h.0 == n) {
                Some(i) => {
                    let h = v.remove(i);
                    v.push(h);
                    v[v.len() - 1].1.clone()
                }
                None => {
                    let h = Hueco::default();
                    if guardar {
                        v.push((n, h.clone()));
                    }
                    h
                }
            }
        };
        hueco.get_or_init(|| {
            seguro(None, || {
                let page = self.doc.page(n).ok()?;
                let list = render::build_display_list(&self.doc, &page).ok()?;
                Some(Hoja { page, list })
            })
        });
        if guardar {
            let mut v = coger(&self.hojas);
            let mut total: usize = v.iter().map(|h| bytes(&h.1)).sum();
            while v.len() > 1 && (total > MAX_BYTES || v.len() > MAX_HOJAS) {
                total -= bytes(&v.remove(0).1);
            }
        }
        hueco
    }
}

/// Convierte el documento a PDF en memoria: Word con F-Office, PowerPoint con office2pdf.
fn abrir(ruta: &str) -> Option<Document> {
    let datos = std::fs::read(ruta).ok()?;
    let extension = Path::new(ruta).extension().map(|x| x.to_string_lossy().to_ascii_lowercase()).unwrap_or_default();
    let pdf = if ["pptx", "pptm", "ppsx", "ppsm", "potx", "potm"].contains(&extension.as_str()) {
        presentacion(&datos)?
    } else {
        texto(ruta, &datos)?
    };
    Document::from_bytes_with_password(pdf, &[]).ok()
}

fn texto(ruta: &str, datos: &[u8]) -> Option<Vec<u8>> {
    let mut o = f_office::Options::default();
    // El texto final, sin la columna de comentarios ni las marcas de cambios.
    o.markup_mode = f_office::MarkupMode::NoMarkup;
    // Los números de los gráficos, con la coma o el punto de este Windows.
    if let Some(s) = separadores() {
        o.configuration.number_separators = s.parse().ok();
    }
    o.file_name = Path::new(ruta).file_name().map(|n| n.to_string_lossy().into_owned());
    Some(f_office::Document::open(datos, fuentes(), &o).ok()?.value.write_pdf().ok()?.value)
}

/// El separador decimal y el de miles del usuario, como `",."`.
fn separadores() -> Option<String> {
    #[link(name = "kernel32")]
    unsafe extern "system" {
        fn GetLocaleInfoEx(nombre: *const u16, tipo: u32, datos: *mut u16, n: i32) -> i32;
    }
    const DECIMAL: u32 = 0x0E;
    const MILES: u32 = 0x0F;
    [DECIMAL, MILES]
        .into_iter()
        .map(|tipo| {
            let mut b = [0u16; 8];
            let n = unsafe { GetLocaleInfoEx(std::ptr::null(), tipo, b.as_mut_ptr(), b.len() as i32) };
            if n > 1 { char::from_u32(b[0] as u32) } else { None }
        })
        .collect()
}

/// Los hilos donde trabaja office2pdf. El maquetador (Typst) es muy recursivo: con la pila
/// normal (2 MB) una presentación rara podría agotarla y tumbar QuickLook.
fn conversor() -> Option<&'static rayon::ThreadPool> {
    static HILOS: OnceLock<Option<rayon::ThreadPool>> = OnceLock::new();
    HILOS.get_or_init(|| rayon::ThreadPoolBuilder::new().stack_size(64 << 20).build().ok()).as_ref()
}

fn presentacion(datos: &[u8]) -> Option<Vec<u8>> {
    let mut o = ConvertOptions::default();
    // Como en la vista normal de PowerPoint, que también enseña las ocultas.
    o.include_hidden_slides = true;
    // Las de Windows las busca solo; faltan las del usuario y las que Office baja de la nube.
    if let Some(local) = std::env::var_os("LOCALAPPDATA") {
        o.font_paths = [r"Microsoft\Windows\Fonts", r"Microsoft\FontCache\4\CloudFonts"]
            .iter()
            .map(|c| PathBuf::from(&local).join(c))
            .filter(|c| c.is_dir())
            .collect();
    }
    conversor()?.install(|| office2pdf::convert_bytes(datos, Format::Pptx, &o).ok().map(|r| r.pdf))
}

/// Las fuentes del sistema. Se leen una vez; de cada una, solo la descripción hasta que se usa.
fn fuentes() -> &'static FontDatabase {
    static FUENTES: OnceLock<FontDatabase> = OnceLock::new();
    FUENTES.get_or_init(|| {
        let mut db = FontDatabase::new();
        let carpeta = |var: &str, resto: &str| std::env::var_os(var).map(|v| PathBuf::from(v).join(resto));
        // Primero las del usuario; al final, las que Office baja de la nube (Aptos y compañía).
        for c in [
            carpeta("LOCALAPPDATA", r"Microsoft\Windows\Fonts"),
            carpeta("WINDIR", "Fonts"),
            carpeta("LOCALAPPDATA", r"Microsoft\FontCache\4\CloudFonts"),
        ] {
            let mut ficheros = Vec::new();
            listar(&c.unwrap_or_default(), 3, &mut ficheros);
            for f in &ficheros {
                let _ = db.add_files(std::slice::from_ref(f)); // la que no se entienda, no se usa
            }
        }
        db
    })
}

fn listar(carpeta: &Path, niveles: u32, salida: &mut Vec<PathBuf>) {
    let Ok(lista) = std::fs::read_dir(carpeta) else { return };
    let mut v: Vec<_> = lista.flatten().collect();
    v.sort_by_key(|e| e.file_name());
    for e in v {
        let ruta = e.path();
        if e.file_type().is_ok_and(|t| t.is_dir()) {
            if niveles > 0 {
                listar(&ruta, niveles - 1, salida);
            }
        } else if ruta.extension().and_then(|x| x.to_str()).is_some_and(|x| ["ttf", "otf", "ttc", "otc"].iter().any(|y| y.eq_ignore_ascii_case(x))) {
            salida.push(ruta);
        }
    }
}

/// Carga ya las fuentes, para que el primer documento no espere por ellas.
#[unsafe(no_mangle)]
pub extern "C" fn office_preparar() {
    seguro((), || {
        fuentes();
        // office2pdf lee las suyas en la primera conversión: se hace aquí con una diapositiva de nada.
        presentacion(include_bytes!("../vacia.pptx"));
    });
}
/// Abre un documento de Word o una presentación. `estado`: 0 = bien, 2 = no se puede abrir.
///
/// # Safety
/// `ruta` son `nr` unidades UTF-16 y `clave` son `nc` bytes; `estado` es válido.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn cota_abrir(ruta: *const u16, nr: usize, clave: *const u8, nc: usize, estado: *mut u32) -> *mut Doc {
    let _ = (clave, nc);
    let ruta = unsafe { String::from_utf16_lossy(std::slice::from_raw_parts(ruta, nr)) };
    let (p, e) = seguro((std::ptr::null_mut(), 2), || match abrir(&ruta) {
        Some(doc) if doc.page_count() > 0 => (Box::into_raw(Box::new(Doc { doc, hojas: Mutex::default() })), 0),
        _ => (std::ptr::null_mut(), 2),
    });
    unsafe { *estado = e };
    p
}

/// # Safety
/// `d` viene de `cota_abrir` y nadie más lo está usando.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn cota_cerrar(d: *mut Doc) {
    if !d.is_null() {
        seguro((), || drop(unsafe { Box::from_raw(d) }));
    }
}

/// # Safety
/// `d` viene de `cota_abrir`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn cota_paginas(d: *const Doc) -> u32 {
    seguro(0, || unsafe { &*d }.doc.page_count() as u32)
}

/// Tamaño (ya girada) de la hoja `n`, en puntos, en `tam[0]` y `tam[1]`.
///
/// # Safety
/// `d` viene de `cota_abrir`; `tam` apunta a dos f64.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn cota_tam(d: *const Doc, n: u32, tam: *mut f64) -> u32 {
    let Some((w, h)) = seguro(None, || unsafe { &*d }.doc.page(n as usize).ok().map(|p| p.size())) else { return 0 };
    unsafe {
        *tam = w;
        *tam.add(1) = h;
    }
    1
}

/// Pinta en `destino` (BGRA opaco, `w` × `h` × 4 bytes) el rectángulo que
/// empieza en el píxel (x, y) de la hoja `n` a `zoom` píxeles por punto.
/// Devuelve 1 si ha ido bien.
///
/// # Safety
/// `d` viene de `cota_abrir`; `destino` tiene `w * h * 4` bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn cota_pintar(
    d: *const Doc, n: u32, zoom: f64, x: u32, y: u32, w: u32, h: u32, destino: *mut u8, miniatura: u32,
) -> u32 {
    if w == 0 || h == 0 {
        return 0;
    }
    let (d, destino) = unsafe { (&*d, std::slice::from_raw_parts_mut(destino, w as usize * h as usize * 4)) };
    seguro(0, || {
        let hueco = d.hoja(n as usize, miniatura == 0);
        let Some(Some(hoja)) = hueco.get() else { return 0 };
        let mosaicos: Vec<(u32, u32)> = (0..h).step_by(LADO as usize).flat_map(|ty| (0..w).step_by(LADO as usize).map(move |tx| (tx, ty))).collect();
        let siguiente = AtomicUsize::new(0);
        let salida = Mutex::new(destino);
        let tarea = || {
            while let Some(&(tx, ty)) = mosaicos.get(siguiente.fetch_add(1, Relaxed)) {
                let (tw, th) = (LADO.min(w - tx), LADO.min(h - ty));
                let mut p = render::render_tile(&hoja.list, &hoja.page, zoom, x + tx, y + ty, tw, th).data;
                for c in p.chunks_exact_mut(4) {
                    c.swap(0, 2);
                }
                let ancho = tw as usize * 4;
                let mut out = coger(&salida);
                for (i, fila) in p.chunks_exact(ancho).enumerate() {
                    let a = ((ty as usize + i) * w as usize + tx as usize) * 4;
                    out[a..a + ancho].copy_from_slice(fila);
                }
            }
        };
        let hilos = if miniatura != 0 { 1 } else { std::thread::available_parallelism().map_or(4, |n| n.get()).min(12) };
        if hilos.min(mosaicos.len()) <= 1 {
            tarea();
        } else {
            // Si un hilo falla, `scope` vuelve a lanzar el fallo aquí y lo recoge `seguro`.
            std::thread::scope(|s| {
                for _ in 0..hilos.min(mosaicos.len()) {
                    let _ = std::thread::Builder::new().stack_size(16 << 20).spawn_scoped(s, tarea);
                }
            });
            // Por si el sistema no ha dejado crear hilos.
            tarea();
        }
        1
    })
}

/// El texto de la hoja `n`, para seleccionar y copiar. Devuelve cuántas letras tiene y, si caben en
/// `capacidad`, escribe de cada una su código y su línea en `letras` (2 por letra) y en `cajas`
/// (6 por letra) su rectángulo x0, y0, x1, y1 y la dirección de escritura, en puntos desde la
/// esquina de arriba a la izquierda de la hoja.
///
/// # Safety
/// `d` viene de `cota_abrir`; `letras` tiene `2 * capacidad` u32 y `cajas` `6 * capacidad` f32.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn cota_texto(d: *const Doc, n: u32, letras: *mut u32, cajas: *mut f32, capacidad: u32) -> u32 {
    seguro(0, || {
        let d = unsafe { &*d };
        let Ok(page) = d.doc.page(n as usize) else { return 0 };
        let Ok(texto) = render::extract_text(&d.doc, &page) else { return 0 };
        let total = texto.chars.len() as u32;
        if total == 0 || total > capacidad {
            return total;
        }
        let (m, _, _) = render::page_matrix(&page, 1.0);
        let letras = unsafe { std::slice::from_raw_parts_mut(letras, total as usize * 2) };
        let cajas = unsafe { std::slice::from_raw_parts_mut(cajas, total as usize * 6) };
        for (i, c) in texto.chars.iter().enumerate() {
            let q = c.quad.map(|p| m.apply_f32(p));
            let (mut x0, mut y0, mut x1, mut y1) = (q[0].x, q[0].y, q[0].x, q[0].y);
            for p in &q[1..] {
                (x0, y0, x1, y1) = (x0.min(p.x), y0.min(p.y), x1.max(p.x), y1.max(p.y));
            }
            let (dx, dy) = (q[1].x - q[0].x, q[1].y - q[0].y);
            letras[i * 2] = c.c as u32;
            letras[i * 2 + 1] = c.line;
            cajas[i * 6..i * 6 + 6].copy_from_slice(&[x0, y0, x1, y1, dx, dy]);
        }
        total
    })
}
