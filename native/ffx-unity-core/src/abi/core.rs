/// The current C ABI revision.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_abi_version() -> u32 {
    1
}
