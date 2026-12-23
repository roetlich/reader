{ pkgs ? import <nixpkgs> {} }:
pkgs.mkShell {
  packages = with pkgs; [ dotnet-sdk_11 gnumake jdk21_headless python3 ];
  LD_LIBRARY_PATH = pkgs.lib.makeLibraryPath (with pkgs; [
    fontconfig freetype libglvnd libice libsm libx11 libxcb libxcursor libxext
    libxfixes libxi libxinerama libxkbcommon libxrandr libxrender libxtst
  ]);
}
