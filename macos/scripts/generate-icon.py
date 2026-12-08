#!/usr/bin/env python3
"""Generate macOS AppIcon.icns for eta-bar in the Obsidian Ceramic aesthetic using native CoreGraphics via Swift."""

import argparse
import os
import shutil
import struct
import subprocess
import tempfile

SWIFT_ICON_GENERATOR = r'''
import AppKit
import CoreGraphics
import Foundation

func color(_ hex: UInt32, alpha: CGFloat = 1.0) -> CGColor {
    let r = CGFloat((hex >> 16) & 0xFF) / 255.0
    let g = CGFloat((hex >> 8) & 0xFF) / 255.0
    let b = CGFloat(hex & 0xFF) / 255.0
    return CGColor(srgbRed: r, green: g, blue: b, alpha: alpha)
}

func renderIcon(pixelSize: Int, to url: URL) throws {
    let size = CGFloat(pixelSize)
    guard let rep = NSBitmapImageRep(
        bitmapDataPlanes: nil,
        pixelsWide: pixelSize,
        pixelsHigh: pixelSize,
        bitsPerSample: 8,
        samplesPerPixel: 4,
        hasAlpha: true,
        isPlanar: false,
        colorSpaceName: .deviceRGB,
        bytesPerRow: 0,
        bitsPerPixel: 0
    ) else {
        fatalError("Failed to create bitmap")
    }
    rep.size = NSSize(width: size, height: size)

    NSGraphicsContext.saveGraphicsState()
    guard let nsCtx = NSGraphicsContext(bitmapImageRep: rep) else {
        fatalError("Failed to create graphics context")
    }
    NSGraphicsContext.current = nsCtx
    let ctx = nsCtx.cgContext
    ctx.setAllowsAntialiasing(true)
    ctx.setShouldAntialias(true)

    let scale = size / 1024.0
    ctx.scaleBy(x: scale, y: scale)

    // macOS standard squircle padding inside 1024x1024 canvas.
    let tileRect = CGRect(x: 100, y: 100, width: 824, height: 824)
    let tileRadius: CGFloat = 186
    let tilePath = CGPath(roundedRect: tileRect, cornerWidth: tileRadius, cornerHeight: tileRadius, transform: nil)

    // Outer ambient shadow
    ctx.saveGState()
    ctx.setShadow(offset: CGSize(width: 0, height: -24), blur: 48, color: color(0x000000, alpha: 0.42))
    ctx.addPath(tilePath)
    ctx.setFillColor(color(0x07080A, alpha: 1.0))
    ctx.fillPath()
    ctx.restoreGState()

    // Clip to ceramic tile and draw subtle Obsidian gradient + radial sheen
    ctx.saveGState()
    ctx.addPath(tilePath)
    ctx.clip()

    let colorSpace = CGColorSpace(name: CGColorSpace.sRGB)!
    let bgGrad = CGGradient(
        colorsSpace: colorSpace,
        colors: [color(0x131720), color(0x090B0F), color(0x050608)] as CFArray,
        locations: [0.0, 0.52, 1.0]
    )!
    ctx.drawLinearGradient(
        bgGrad,
        start: CGPoint(x: 512, y: 924),
        end: CGPoint(x: 512, y: 100),
        options: []
    )

    // Subtle cool sapphire top-left ceramic sheen
    let sheenGrad = CGGradient(
        colorsSpace: colorSpace,
        colors: [color(0x2F7CF6, alpha: 0.14), color(0x2F7CF6, alpha: 0.0)] as CFArray,
        locations: [0.0, 1.0]
    )!
    ctx.drawRadialGradient(
        sheenGrad,
        startCenter: CGPoint(x: 340, y: 780),
        startRadius: 0,
        endCenter: CGPoint(x: 340, y: 780),
        endRadius: 560,
        options: [.drawsAfterEndLocation]
    )
    ctx.restoreGState()

    // Specular rim border
    let strokeInset: CGFloat = 4
    let rimRect = tileRect.insetBy(dx: strokeInset, dy: strokeInset)
    let rimPath = CGPath(roundedRect: rimRect, cornerWidth: tileRadius - strokeInset, cornerHeight: tileRadius - strokeInset, transform: nil)
    ctx.addPath(rimPath)
    ctx.setStrokeColor(color(0xFFFFFF, alpha: 0.16))
    ctx.setLineWidth(8)
    ctx.strokePath()

    // Top minimal HUD drag capsule whisper
    let grabRect = CGRect(x: 422, y: 774, width: 180, height: 22)
    let grabPath = CGPath(roundedRect: grabRect, cornerWidth: 11, cornerHeight: 11, transform: nil)
    ctx.addPath(grabPath)
    ctx.setFillColor(color(0xFFFFFF, alpha: 0.22))
    ctx.fillPath()

    // Row 1 (Primary active progress bar with emerald completed accent / sapphire fill)
    let dot1Rect = CGRect(x: 204, y: 556, width: 62, height: 62)
    ctx.saveGState()
    ctx.setShadow(offset: .zero, blur: 22, color: color(0x2F7CF6, alpha: 0.72))
    ctx.setFillColor(color(0x3B82F6))
    ctx.fillEllipse(in: dot1Rect)
    ctx.restoreGState()

    let track1Rect = CGRect(x: 306, y: 547, width: 514, height: 80)
    let track1Path = CGPath(roundedRect: track1Rect, cornerWidth: 40, cornerHeight: 40, transform: nil)
    ctx.addPath(track1Path)
    ctx.setFillColor(color(0xFFFFFF, alpha: 0.11))
    ctx.fillPath()

    let fill1Width: CGFloat = 392
    let fill1Rect = CGRect(x: 306, y: 547, width: fill1Width, height: 80)
    let fill1Path = CGPath(roundedRect: fill1Rect, cornerWidth: 40, cornerHeight: 40, transform: nil)
    ctx.saveGState()
    ctx.addPath(fill1Path)
    ctx.clip()
    let fill1Grad = CGGradient(
        colorsSpace: colorSpace,
        colors: [color(0x2563EB), color(0x3B82F6), color(0x60A5FA)] as CFArray,
        locations: [0.0, 0.6, 1.0]
    )!
    ctx.drawLinearGradient(
        fill1Grad,
        start: CGPoint(x: 306, y: 587),
        end: CGPoint(x: 306 + fill1Width, y: 587),
        options: []
    )
    ctx.restoreGState()

    // Hairline divider between rows
    ctx.setFillColor(color(0xFFFFFF, alpha: 0.09))
    ctx.fill(CGRect(x: 204, y: 462, width: 616, height: 4))

    // Row 2 (Secondary progress bar + emerald accent dot suggesting completed/attention balance)
    let dot2Rect = CGRect(x: 204, y: 314, width: 62, height: 62)
    ctx.saveGState()
    ctx.setShadow(offset: .zero, blur: 20, color: color(0x34D399, alpha: 0.65))
    ctx.setFillColor(color(0x34D399))
    ctx.fillEllipse(in: dot2Rect)
    ctx.restoreGState()

    let track2Rect = CGRect(x: 306, y: 305, width: 514, height: 80)
    let track2Path = CGPath(roundedRect: track2Rect, cornerWidth: 40, cornerHeight: 40, transform: nil)
    ctx.addPath(track2Path)
    ctx.setFillColor(color(0xFFFFFF, alpha: 0.10))
    ctx.fillPath()

    let fill2Width: CGFloat = 256
    let fill2Rect = CGRect(x: 306, y: 305, width: fill2Width, height: 80)
    let fill2Path = CGPath(roundedRect: fill2Rect, cornerWidth: 40, cornerHeight: 40, transform: nil)
    ctx.saveGState()
    ctx.addPath(fill2Path)
    ctx.clip()
    let fill2Grad = CGGradient(
        colorsSpace: colorSpace,
        colors: [color(0x10B981, alpha: 0.88), color(0x34D399)] as CFArray,
        locations: [0.0, 1.0]
    )!
    ctx.drawLinearGradient(
        fill2Grad,
        start: CGPoint(x: 306, y: 345),
        end: CGPoint(x: 306 + fill2Width, y: 345),
        options: []
    )
    ctx.restoreGState()

    NSGraphicsContext.restoreGraphicsState()

    guard let pngData = rep.representation(using: .png, properties: [:]) else {
        fatalError("Failed to encode PNG")
    }
    try pngData.write(to: url)
}

let args = CommandLine.arguments
guard args.count >= 2 else { fatalError("Expected output iconset path") }
let iconsetDir = URL(fileURLWithPath: args[1], isDirectory: true)
try FileManager.default.createDirectory(at: iconsetDir, withIntermediateDirectories: true)

let specs: [(String, Int)] = [
    ("icon_16x16.png", 16),
    ("icon_16x16@2x.png", 32),
    ("icon_32x32.png", 32),
    ("icon_32x32@2x.png", 64),
    ("icon_128x128.png", 128),
    ("icon_128x128@2x.png", 256),
    ("icon_256x256.png", 256),
    ("icon_256x256@2x.png", 512),
    ("icon_512x512.png", 512),
    ("icon_512x512@2x.png", 1024),
]

for (filename, px) in specs {
    try renderIcon(pixelSize: px, to: iconsetDir.appendingPathComponent(filename))
}

if args.count >= 3, !args[2].isEmpty {
    let icoDir = URL(fileURLWithPath: args[2], isDirectory: true)
    try FileManager.default.createDirectory(at: icoDir, withIntermediateDirectories: true)
    for px in [16, 32, 48, 64, 128, 256] {
        try renderIcon(pixelSize: px, to: icoDir.appendingPathComponent("icon_\(px).png"))
    }
}
'''


def pack_ico(size_png_pairs: list[tuple[int, str]], out_ico_path: str) -> None:
    os.makedirs(os.path.dirname(out_ico_path), exist_ok=True)
    header = struct.pack("<HHH", 0, 1, len(size_png_pairs))
    offset = 6 + 16 * len(size_png_pairs)
    directory = bytearray()
    payloads = bytearray()

    for px, png_path in size_png_pairs:
        with open(png_path, "rb") as f:
            data = f.read()
        dim = 0 if px >= 256 else px
        directory.extend(struct.pack("<BBBBHHII", dim, dim, 0, 0, 1, 32, len(data), offset))
        payloads.extend(data)
        offset += len(data)

    with open(out_ico_path, "wb") as f:
        f.write(header)
        f.write(directory)
        f.write(payloads)


def main() -> None:
    parser = argparse.ArgumentParser(description="Generate macOS AppIcon.icns and/or Windows AppIcon.ico for eta-bar")
    parser.add_argument(
        "--output",
        default=os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "Resources", "AppIcon.icns"),
        help="Path to write AppIcon.icns (pass empty string to skip)",
    )
    parser.add_argument(
        "--ico",
        default="",
        help="Optional path to write multi-size Windows AppIcon.ico",
    )
    parser.add_argument(
        "--preview",
        default="",
        help="Optional path to copy 512x512@2x PNG for visual inspection",
    )
    args = parser.parse_args()

    out_path = os.path.abspath(args.output) if args.output else ""
    ico_path = os.path.abspath(args.ico) if args.ico else ""

    with tempfile.TemporaryDirectory() as tmpdir:
        swift_file = os.path.join(tmpdir, "gen_icon.swift")
        iconset_dir = os.path.join(tmpdir, "AppIcon.iconset")
        ico_dir = os.path.join(tmpdir, "ico_pngs") if ico_path else ""
        with open(swift_file, "w", encoding="utf-8") as f:
            f.write(SWIFT_ICON_GENERATOR)

        cmd = ["swift", swift_file, iconset_dir]
        if ico_dir:
            cmd.append(ico_dir)
        subprocess.run(cmd, check=True)

        if out_path:
            os.makedirs(os.path.dirname(out_path), exist_ok=True)
            subprocess.run(["iconutil", "-c", "icns", iconset_dir, "-o", out_path], check=True)
            print(f"Generated {out_path}")

        if ico_path:
            pairs = [(px, os.path.join(ico_dir, f"icon_{px}.png")) for px in (16, 32, 48, 64, 128, 256)]
            pack_ico(pairs, ico_path)
            print(f"Generated {ico_path}")

        if args.preview:
            preview_abs = os.path.abspath(args.preview)
            os.makedirs(os.path.dirname(preview_abs), exist_ok=True)
            shutil.copyfile(os.path.join(iconset_dir, "icon_512x512@2x.png"), preview_abs)


if __name__ == "__main__":
    main()
