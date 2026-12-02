const fs = require('fs');
let content = fs.readFileSync('pubspec.yaml', 'utf8');

if (!content.includes('flutter_launcher_icons:')) {
    content += `\nflutter_launcher_icons:\n  android: "launcher_icon"\n  ios: true\n  image_path: "assets/logo.png"\n`;
    fs.writeFileSync('pubspec.yaml', content);
}
