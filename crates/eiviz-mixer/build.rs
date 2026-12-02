fn main() {
    println!("cargo:rerun-if-env-changed=EIVIZ_PRO_MODULE_PUBLIC_KEY");
    #[cfg(target_os = "macos")]
    compile_av_pump();
    #[cfg(target_os = "macos")]
    compile_audio_tap();
}

#[cfg(target_os = "macos")]
fn compile_audio_tap() {
    println!("cargo:rerun-if-changed=native/macos/audio_tap.m");
    println!("cargo:rerun-if-changed=native/macos/audio_tap.h");
    cc::Build::new()
        .file("native/macos/audio_tap.m")
        .include("native/macos")
        .flag("-fobjc-arc")
        .compile("eiviz_audio_tap");
    println!("cargo:rustc-link-lib=framework=AppKit");
    println!("cargo:rustc-link-lib=framework=CoreAudio");
    println!("cargo:rustc-link-lib=framework=AudioToolbox");
}

#[cfg(target_os = "macos")]
fn compile_av_pump() {
    println!("cargo:rerun-if-changed=native/macos/av_pump.m");
    println!("cargo:rerun-if-changed=native/macos/av_pump.h");
    cc::Build::new()
        .file("native/macos/av_pump.m")
        .include("native/macos")
        .flag("-fobjc-arc")
        .compile("eiviz_av_pump");
    println!("cargo:rustc-link-lib=framework=AVFoundation");
    println!("cargo:rustc-link-lib=framework=CoreMedia");
    println!("cargo:rustc-link-lib=framework=CoreVideo");
    println!("cargo:rustc-link-lib=framework=VideoToolbox");
    println!("cargo:rustc-link-lib=framework=CoreImage");
    println!("cargo:rustc-link-lib=framework=CoreAudio");
    println!("cargo:rustc-link-lib=framework=Foundation");
}
