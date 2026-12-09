// Uses Sharp from the local environment; it is not a CTI runtime dependency.
const fs = require('node:fs');
const path = require('node:path');
const sharp = require(process.env.CTI_SHARP_MODULE || 'sharp');

async function main() {
    const assets = path.join(__dirname, '..', 'app', 'cti-desktop', 'Assets');
    const svg = fs.readFileSync(path.join(assets, 'cti.svg'));
    const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
    const frames = await Promise.all(sizes.map(size =>
        sharp(svg).resize(size, size).png().toBuffer()));
    fs.writeFileSync(path.join(assets, 'cti.png'), frames.at(-1));

    // ICO directory pointing to PNG-compressed, 32-bit icon frames.
    const directory = Buffer.alloc(6 + 16 * sizes.length);
    directory.writeUInt16LE(1, 2);
    directory.writeUInt16LE(sizes.length, 4);
    let offset = directory.length;
    for (const [index, size] of sizes.entries()) {
        const pos = 6 + 16 * index;
        directory[pos] = directory[pos + 1] = size % 256;
        directory.writeUInt16LE(1, pos + 4);
        directory.writeUInt16LE(32, pos + 6);
        directory.writeUInt32LE(frames[index].length, pos + 8);
        directory.writeUInt32LE(offset, pos + 12);
        offset += frames[index].length;
    }
    fs.writeFileSync(path.join(assets, 'cti.ico'), Buffer.concat([directory, ...frames]));
}

main().catch(error => {
    process.stderr.write(error.message + '\n');
    process.exitCode = 1;
});
