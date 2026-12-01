import assert from 'node:assert/strict';
import test from 'node:test';
import { imageDataUrl } from '../src/images.js';

const png = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNQmPP/PwAFVgK77S7+jgAAAABJRU5ErkJggg==';
const gif = 'R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7';
const webp = 'UklGRh4AAABXRUJQVlA4TBEAAAAvAAAAAAfQ//73v/+BiOh/AAA=';

test('accepts supported embedded raster images', () => {
    const pngSource = `data:image/png;base64,${png}`;
    const gifSource = `data:image/gif;base64,${gif}`;
    const webpSource = `data:image/webp;base64,${webp}`;
    assert.equal(imageDataUrl(pngSource), pngSource);
    assert.equal(imageDataUrl(gifSource), gifSource);
    assert.equal(imageDataUrl(webpSource), webpSource);
});

test('finds a progressive JPEG frame before its image data', () => {
    const jpegHeader = Buffer.from([
        0xff, 0xd8,
        0xff, 0xe0, 0x00, 0x04, 0x00, 0x00,
        0xff, 0xc2, 0x00, 0x0b, 0x08, 0x00, 0x01, 0x00, 0x01, 0x01, 0x01, 0x11, 0x00,
        0xff, 0xd9
    ]);
    const source = `data:image/jpeg;base64,${jpegHeader.toString('base64')}`;
    assert.equal(imageDataUrl(source), source);
});

test('rejects external, executable, and mismatched image sources', () => {
    assert.equal(imageDataUrl('https://example.invalid/image.png'), null);
    assert.equal(imageDataUrl('file:///C:/image.png'), null);
    assert.equal(imageDataUrl(`data:image/svg+xml;base64,${btoa('<svg xmlns="http://www.w3.org/2000/svg"/>')}`), null);
    assert.equal(imageDataUrl(`data:image/jpeg;base64,${png}`), null);
    assert.equal(imageDataUrl('data:image/png;base64,!'), null);
});

test('rejects compressed files above the size bound and declared dimensions above the pixel bound', () => {
    const oversizedFile = `${png.slice(0, -2)}${'A'.repeat(1_230_000)}==`;
    assert.equal(imageDataUrl(`data:image/png;base64,${oversizedFile}`), null);

    const declaredDimensions = Buffer.from(png, 'base64');
    declaredDimensions.writeUInt32BE(8192, 16);
    declaredDimensions.writeUInt32BE(8192, 20);
    assert.equal(imageDataUrl(`data:image/png;base64,${declaredDimensions.toString('base64')}`), null);
});
