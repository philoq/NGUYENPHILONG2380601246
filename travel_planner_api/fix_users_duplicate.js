const fs = require('fs');
const file = 'c:\\DoAnCoSo\\travel_planner_api\\Controllers\\UsersController.cs';
let lines = fs.readFileSync(file, 'utf8').split(/\r?\n/);

// We want to delete from line index 146 (line 147) to 273 (line 274).
// Wait, splice takes (start, deleteCount).
// start = 146 (0-indexed line 147)
// deleteCount = 274 - 147 + 1 = 128
lines.splice(146, 128);

fs.writeFileSync(file, lines.join('\n'));
console.log('Deleted duplicate block.');
