const fs = require('fs');
const file = 'c:\\DoAnCoSo\\travel_planner_app\\lib\\screens\\profile_screen.dart';
let content = fs.readFileSync(file, 'utf8');

// Update Avatar on profile screen header
const newHeader = `
              // Avatar
              CircleAvatar(
                radius: 40,
                backgroundColor: primaryColor.withOpacity(0.1),
                backgroundImage: (_profileData!['avatarUrl'] != null && _profileData!['avatarUrl'] != "") 
                    ? NetworkImage('\${ApiConfig.baseUrl.replaceAll('/api', '')}\${_profileData!['avatarUrl']}')
                    : null,
                child: (_profileData!['avatarUrl'] == null || _profileData!['avatarUrl'] == "") 
                    ? Text(
                        (_profileData!['fullName'] != null && _profileData!['fullName'].isNotEmpty)
                            ? _profileData!['fullName'][0].toUpperCase()
                            : _profileData!['username'][0].toUpperCase(),
                        style: GoogleFonts.nunito(
                            fontSize: 32,
                            fontWeight: FontWeight.w900,
                            color: primaryColor),
                      )
                    : null,
              ),
`;

content = content.replace(
    /CircleAvatar\(\s*radius: 40,\s*backgroundColor: primaryColor\.withOpacity\(0\.1\),\s*child: Text\([\s\S]*?color: primaryColor\),\s*\),\s*\),/m,
    newHeader.trim() + ','
);

// Add Gender under Bio if exists
const bioSection = `
              if (_profileData!['bio'] != null &&
                  _profileData!['bio'].toString().isNotEmpty)
                Padding(
                  padding: const EdgeInsets.symmetric(horizontal: spaceL),
                  child: Text(
                    _profileData!['bio'],
                    textAlign: TextAlign.center,
                    style: GoogleFonts.nunito(fontSize: 14, color: textPrimary),
                  ),
                ),
              if (_profileData!['gender'] != null &&
                  _profileData!['gender'].toString().isNotEmpty)
                Padding(
                  padding: const EdgeInsets.only(top: 8),
                  child: Row(
                    mainAxisAlignment: MainAxisAlignment.center,
                    children: [
                      Icon(Icons.person_outline, size: 16, color: Colors.grey),
                      SizedBox(width: 4),
                      Text(_profileData!['gender'], style: GoogleFonts.nunito(fontSize: 14, color: Colors.grey)),
                    ]
                  ),
                ),
`;

content = content.replace(
    /if \(_profileData!\['bio'\] != null &&\s*_profileData!\['bio'\].toString\(\)\.isNotEmpty\)[\s\S]*?color: textPrimary\),\s*\),\s*\),/m,
    bioSection.trim()
);

// Update EditProfileScreen call
content = content.replace(
    /final changed = await Navigator\.push\(\s*context,\s*MaterialPageRoute\(\s*builder: \(_\) => EditProfileScreen\(\s*currentFullName: _profileData!\['fullName'\] \?\? '',\s*currentEmail: _profileData!\['email'\] \?\? '',\s*currentBio: _profileData!\['bio'\] \?\? '',\s*\),\s*\),\s*\);/m,
    `final changed = await Navigator.push(
                        context,
                        MaterialPageRoute(
                          builder: (_) => EditProfileScreen(
                            currentFullName: _profileData!['fullName'] ?? '',
                            currentEmail: _profileData!['email'] ?? '',
                            currentBio: _profileData!['bio'] ?? '',
                            currentUsername: _profileData!['username'] ?? '',
                            currentGender: _profileData!['gender'] ?? '',
                            currentAvatar: _profileData!['avatarUrl'] ?? '',
                          ),
                        ),
                      );`
);

fs.writeFileSync(file, content);
console.log('profile_screen.dart updated');
