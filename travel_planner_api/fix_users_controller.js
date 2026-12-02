const fs = require('fs');
const file = 'c:\\DoAnCoSo\\travel_planner_api\\Controllers\\UsersController.cs';
let content = fs.readFileSync(file, 'utf8');

const splitToken = '                followerCount = followerCount,';
const parts = content.split(splitToken);
if (parts.length > 1) {
    const newSuffix = `                followerCount = followerCount,
                followingCount = followingCount,
                isFollowing = isFollowing,
                postCount = posts.Count,
                posts = posts
            });
        }

    }

    // CLASS DTO

    public class LoginRequest
    {
        public string Username { get; set; } = null!;
        public string PasswordHash { get; set; } = null!;
    }

    public class UpdateProfileRequest
    {
        public string? FullName { get; set; }
        public string? Email { get; set; }
        public string? Bio { get; set; }
        public string? Username { get; set; }
        public string? Gender { get; set; }
    }
}`;
    
    // We might have multiple occurrences if the file is heavily duplicated. Let's just take the first part.
    content = parts[0] + newSuffix;
    fs.writeFileSync(file, content);
    console.log('Fixed UsersController.cs');
} else {
    console.log('Split token not found');
}
