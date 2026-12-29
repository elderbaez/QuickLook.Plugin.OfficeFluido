//! El `windows-link` original usa `raw-dylib`, que con el Rust GNU necesita un
//! ensamblador (`as.exe`) que Rust no trae. Aquí las funciones se declaran sin más:
//! son de kernel32, que siempre se enlaza.
#![no_std]

#[macro_export]
macro_rules! link {
    ($library:literal $abi:literal $($link_name:literal)? fn $name:ident($($params:tt)*) $(-> $ret:ty)?) => (
        unsafe extern $abi {
            $(#[link_name=$link_name])?
            pub fn $name($($params)*) $(-> $ret)?;
        }
        #[allow(non_camel_case_types)]
        pub type $name = unsafe extern $abi fn($($params)*) $(-> $ret)?;
    )
}