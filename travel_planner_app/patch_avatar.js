const fs = require('fs');
const file = 'c:\\DoAnCoSo\\travel_planner_app\\lib\\screens\\profile_screen.dart';
let content = fs.readFileSync(file, 'utf8');

const target = `              // Avatar
              Container(
                width: 86, height: 86,
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  color: color.withValues(alpha: 0.15),
                  border: Border.all(color: color.withValues(alpha: 0.4), width: 2.5),
                ),
                child: Center(
                  child: Text(
                    username[0].toUpperCase(),
                    style: GoogleFonts.nunito(
                      fontSize: 36,
                      fontWeight: FontWeight.w900,
                      color: color,
                    ),
                  ),
                ),
              ),`;

const replacement = `              // Avatar
              Container(
                width: 86, height: 86,
                decoration: BoxDecoration(
                  shape: BoxShape.circle,
                  color: color.withValues(alpha: 0.15),
                  border: Border.all(color: color.withValues(alpha: 0.4), width: 2.5),
                  image: (_profileData!['avatarUrl'] != null && _profileData!['avatarUrl'].toString().isNotEmpty)
                      ? DecorationImage(
                          image: NetworkImage('\${ApiConfig.baseUrl.replaceAll('/api', '')}\${_profileData!['avatarUrl']}'),
                          fit: BoxFit.cover,
                        )
                      : null,
                ),
                child: (_profileData!['avatarUrl'] == null || _profileData!['avatarUrl'].toString().isEmpty)
                  ? Center(
                      child: Text(
                        username[0].toUpperCase(),
                        style: GoogleFonts.nunito(
                          fontSize: 36,
                          fontWeight: FontWeight.w900,
                          color: color,
                        ),
                      ),
                    )
                  : null,
              ),`;

content = content.replace(target, replacement);
fs.writeFileSync(file, content);
console.log('Avatar patched in profile_screen.dart');
