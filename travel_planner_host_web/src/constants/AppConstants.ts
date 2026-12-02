export const APP_COOKIES = {
  TOKEN: 'mc_host_token',
  USER_ID: 'mc_host_user_id',
  USERNAME: 'mc_host_username',
  IS_HOST: 'mc_host_is_host',
} as const;

export const APP_ROUTES = {
  HOME: '/',
  LOGIN: '/login',
  REGISTER: '/register',
  FEED: '/feed',
  PROFILE: '/profile',
  PROPERTIES: '/properties',
  TRIPS: '/trips',
  SAVED: '/saved',
  NOTIFICATIONS: '/notifications',
  SETTINGS: '/settings',
  PAYMENT: '/payment',
  AI_PLANNER: '/ai-planner',
} as const;

export const API_ENDPOINTS = {
  // Auth & Users
  LOGIN: '/Users/login',
  REGISTER: '/Users/register',
  PROFILE: '/Users/profile',
  UPLOAD_AVATAR: '/Users/upload-avatar',
  CHANGE_PASSWORD: '/Users/change-password',
  SEARCH_USERS: '/Users/search',
  USER_BY_ID: (id: number) => `/Users/${id}/profile`,
  USER_BY_USERNAME: (username: string) => `/Users/by-username/${username}`,
  
  // Posts
  FEED: '/Posts/feed',
  POSTS: '/Posts',
  POST_BY_ID: (id: number) => `/Posts/${id}`,
  TOGGLE_LIKE_POST: (id: number) => `/Posts/${id}/like`,
  TOGGLE_SAVE_POST: (id: number) => `/Posts/${id}/save`,
  TOGGLE_FOLLOW: (targetId: number) => `/Posts/${targetId}/toggle-follow`,
  
  // Comments
  POST_COMMENTS: (postId: number) => `/Posts/${postId}/comments`,
  COMMENT_BY_ID: (id: number) => `/Posts/comments/${id}`,
  TOGGLE_LIKE_COMMENT: (id: number) => `/Posts/comments/${id}/like`,
  
  // Itineraries
  ITINERARIES: '/Itineraries',
  ITINERARY_BY_ID: (id: number) => `/Itineraries/${id}`,
  ITINERARY_FULL: (id: number) => `/Itineraries/full/${id}`,
  CLONE_ITINERARY: (id: number) => `/Itineraries/${id}/clone`,
  ITINERARY_CHAT: (id: number) => `/Itineraries/${id}/chat`,
  OPTIMIZE_ITINERARY: (id: number) => `/Itineraries/${id}/optimize`,
  APPLY_OPTIMIZED: (id: number) => `/Itineraries/${id}/apply-optimized`,
  
  // Itinerary Members
  MY_INVITATIONS: '/ItineraryMembers/my-invitations',
  INVITE_MEMBER: '/ItineraryMembers/invite',
  ACCEPT_INVITATION: (id: number) => `/ItineraryMembers/accept/${id}`,
  DECLINE_INVITATION: (id: number) => `/ItineraryMembers/decline/${id}`,
  KICK_MEMBER: (itineraryId: number, userId: number) => `/ItineraryMembers/kick/${itineraryId}/${userId}`,
  PROMOTE_MEMBER: (itineraryId: number, userId: number) => `/ItineraryMembers/promote/${itineraryId}/${userId}`,
  DEMOTE_MEMBER: (itineraryId: number, userId: number) => `/ItineraryMembers/demote/${itineraryId}/${userId}`,
  
  // Itinerary Days
  ITINERARY_DAYS: '/ItineraryDays',
  DAYS_BY_ITINERARY: (itineraryId: number) => `/ItineraryDays/by-itinerary/${itineraryId}`,
  GENERATE_DAYS: '/ItineraryDays/generate',
  DAY_BY_ID: (id: number) => `/ItineraryDays/${id}`,
  
  // Itinerary Destinations
  ITINERARY_DESTINATIONS: '/ItineraryDestinations',
  DESTINATIONS_BY_DAY: (dayId: number) => `/ItineraryDestinations/by-day/${dayId}`,
  DESTINATION_BY_ID: (id: number) => `/ItineraryDestinations/${id}`,
  
  // Locations
  SEARCH_LOCATIONS: '/Locations/search',
  
  // Expenses
  EXPENSES: '/Expenses',
  EXPENSE_BY_ID: (id: number) => `/Expenses/${id}`,
  EXPENSES_SUMMARY: (itineraryId: number) => `/Expenses/Itinerary/${itineraryId}/splits/summary`,
  
  // AI Planner
  AI_GENERATE: '/AiItinerary/generate',
  AI_SAVE: '/AiItinerary/save',
  
  // Notifications
  NOTIFICATIONS: '/Notifications',
  MARK_READ: (id: number) => `/Notifications/${id}/read`,
  MARK_ALL_READ: '/Notifications/read-all',
  
  // Properties (Host)
  PROPERTIES: '/Properties',
  HOST_PROPERTIES: '/Properties/Host',
  PROPERTY_BY_ID: (id: number | string) => `/Properties/${id}`,
  TOGGLE_PROPERTY_STATUS: (id: number | string) => `/Properties/${id}/toggle-status`,
  
  // Bookings
  MY_BOOKINGS: '/Bookings/MyBookings',
  HOST_TRANSACTIONS: '/Bookings/Host/Transactions',
  HOST_REVENUE: '/Bookings/Host/Revenue',
} as const;

export const APP_MESSAGES = {
  ERRORS: {
    UNKNOWN: 'Đã có lỗi xảy ra',
    NETWORK: 'Không thể kết nối đến máy chủ.',
    SESSION_EXPIRED: 'Phiên đăng nhập đã hết hạn, vui lòng đăng nhập lại.',
    UNAUTHORIZED: 'Bạn không có quyền thực hiện hành động này.',
    SERVER_ERROR: 'Lỗi hệ thống. Vui lòng thử lại sau.',
  },
  SUCCESS: {
    LOGIN: 'Đăng nhập thành công!',
    REGISTER: 'Đăng ký thành công!',
    UPDATE_PROFILE: 'Cập nhật hồ sơ thành công!',
    CREATE_POST: 'Đăng bài thành công!',
    CREATE_ITINERARY: 'Tạo lịch trình thành công!',
  }
} as const;
