const fs = require('fs');
const file = 'c:\\DoAnCoSo\\travel_planner_app\\lib\\screens\\profile_screen.dart';
let content = fs.readFileSync(file, 'utf8');

const regex = /final bool\? isUpdated = await Navigator\.push\([\s\S]*?EditProfileScreen\([\s\S]*?\),[\s\S]*?\),[\s\S]*?\);/;

const newCode = `
                      final bool? isUpdated = await Navigator.push(
                        context,
                        MaterialPageRoute(
                          builder: (_) => EditProfileScreen(
                            currentFullName: fullName,
                            currentEmail: emailInfo,
                            currentBio: bioInfo,
                            currentUsername: _profileData!['username'] ?? '',
                            currentGender: _profileData!['gender'] ?? '',
                            currentAvatar: _profileData!['avatarUrl'] ?? '',
                          ),
                        ),
                      );
`;

content = content.replace(regex, newCode.trim());

fs.writeFileSync(file, content);
console.log('profile_screen.dart updated completely');
