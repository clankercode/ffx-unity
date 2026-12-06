// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B112, texture-high): opt-in diagnostic logger for game cluster texture sizes.

//! When `FFXU_LOG_TEX_SIZES` is set, chains `Phyre_PBinary_loadClusterTextures` (`0x00465ab0`)
//! and `PTexture2DD3D11_CreateDeviceTexture` (`0x0058fc20`) to log the live `W x H` and mip
//! count the game creates for each cluster's 2D textures. Registers no hooks when unset.
use std::cell::RefCell;

use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

const LOAD_CLUSTER_TEXTURES: u32 = 0x0046_5ab0;
const CREATE_DEVICE_TEXTURE_2D: u32 = 0x0058_fc20;
const RENDER_INTERFACE_QUALITY: u32 = 0x00c9_6240;

thread_local! {
    static CLUSTER: RefCell<String> = const { RefCell::new(String::new()) };
}

pub fn register(table: &mut Table) {
    if std::env::var("FFXU_LOG_TEX_SIZES").ok().as_deref() != Some("1") {
        return;
    }
    for (at, link) in [
        (LOAD_CLUSTER_TEXTURES, Link::Rust(load_cluster as _)),
        (CREATE_DEVICE_TEXTURE_2D, Link::Rust(create_tex_2d as _)),
    ] {
        if !table.chain(at, link) {
            eprintln!("ffxu tex-audit: no port at {at:#x}");
        }
    }
}

fn read_cstr(e: &Exec, ptr: u32) -> String {
    if ptr == 0 {
        return String::new();
    }
    let arena = e.arena();
    let mem = e.mem();
    let mut bytes = Vec::with_capacity(64);
    for i in 0..256u32 {
        let at = ptr.wrapping_add(i);
        if !arena.is_mapped(at, 1) {
            break;
        }
        let b: u8 = mem.read(at);
        if b == 0 {
            break;
        }
        bytes.push(b);
    }
    String::from_utf8_lossy(&bytes).into_owned()
}

fn load_cluster(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let name = args.stack.get(2).copied().map_or_else(String::new, |p| read_cstr(e, p));
    let prev = CLUSTER.with(|c| c.replace(name));
    let ret = next.call(e, args);
    CLUSTER.with(|c| {
        *c.borrow_mut() = prev;
    });
    ret
}

fn create_tex_2d(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let this = args.ecx;
    let arena = e.arena();
    let mem = e.mem();
    if this != 0 && arena.is_mapped(this, 0x24) {
        let mips: u32 = mem.read(this.wrapping_add(0x0c));
        let w: u32 = mem.read(this.wrapping_add(0x1c));
        let h: u32 = mem.read(this.wrapping_add(0x20));
        let q: i64 = if arena.is_mapped(RENDER_INTERFACE_QUALITY, 4) {
            i64::from(mem.read::<u32>(RENDER_INTERFACE_QUALITY))
        } else {
            -1
        };
        CLUSTER.with(|c| {
            let name = c.borrow();
            let cluster = if name.is_empty() { "<direct>" } else { name.as_str() };
            eprintln!(
                "ffxu tex-audit: game cluster={cluster} w={w} h={h} mips={} q={q}",
                mips.saturating_add(1)
            );
        });
    }
    next.call(e, args)
}
