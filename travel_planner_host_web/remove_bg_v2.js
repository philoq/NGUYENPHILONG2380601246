const Jimp = require('jimp');

async function processImage() {
  try {
    const image = await Jimp.read('public/logo.png');
    console.log('Original width:', image.bitmap.width, 'height:', image.bitmap.height);
    
    const tlRed = image.bitmap.data[0];
    const tlGreen = image.bitmap.data[1];
    const tlBlue = image.bitmap.data[2];
    console.log('Top left pixel:', tlRed, tlGreen, tlBlue);
    
    // Flood fill algorithm from top-left (0, 0)
    // Jimp doesn't have a built-in flood fill, so let's do a threshold based on the top-left color.
    
    // Let's assume the background is anything close to the top-left pixel.
    image.scan(0, 0, image.bitmap.width, image.bitmap.height, function (x, y, idx) {
      const r = this.bitmap.data[idx + 0];
      const g = this.bitmap.data[idx + 1];
      const b = this.bitmap.data[idx + 2];
      
      const diff = Math.abs(r - tlRed) + Math.abs(g - tlGreen) + Math.abs(b - tlBlue);
      
      if (diff < 40) { // Tolerant to some noise
        this.bitmap.data[idx + 3] = 0; // completely transparent
      } else if (diff < 80) {
        // smooth edge
        const opacity = Math.floor(255 * ((diff - 40) / 40));
        this.bitmap.data[idx + 3] = Math.min(this.bitmap.data[idx + 3], opacity);
      }
    });

    await image.writeAsync('public/logo_transparent.png');
    console.log('Wrote logo_transparent.png successfully!');
  } catch (e) {
    console.error(e);
  }
}

processImage();
