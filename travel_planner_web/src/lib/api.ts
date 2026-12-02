import Cookies from 'js-cookie';
import axiosClient, { BASE_URL } from './axiosClient';
import { APP_COOKIES, API_ENDPOINTS } from '@/constants/AppConstants';
import { clearPlannerDraft, keepOnlyPlannerAccount } from './plannerDraft';

export { BASE_URL };

// ── Token helpers ──────────────────────────────────────────────
export const getToken = () => Cookies.get(APP_COOKIES.TOKEN) ?? '';
export const getUserId = () => parseInt(Cookies.get(APP_COOKIES.USER_ID) ?? '0', 10);
export const getUsername = () => Cookies.get(APP_COOKIES.USERNAME) ?? '';
export const getIsHost = () => Cookies.get(APP_COOKIES.IS_HOST) === 'true';

export const saveAuth = (token: string, userId: number, username: string, isHost: boolean = false) => {
  if (typeof window !== 'undefined') { try { keepOnlyPlannerAccount(localStorage, userId); } catch {} }
  const opts = { expires: 7, sameSite: 'strict' as const };
  Cookies.set(APP_COOKIES.TOKEN, token, opts);
  Cookies.set(APP_COOKIES.USER_ID, String(userId), opts);
  Cookies.set(APP_COOKIES.USERNAME, username, opts);
  Cookies.set(APP_COOKIES.IS_HOST, String(isHost), opts);
};

export const clearAuth = () => {
  if (typeof window !== 'undefined') { try { clearPlannerDraft(localStorage, getUserId()); } catch {} }
  Cookies.remove(APP_COOKIES.TOKEN);
  Cookies.remove(APP_COOKIES.USER_ID);
  Cookies.remove(APP_COOKIES.USERNAME);
  Cookies.remove(APP_COOKIES.IS_HOST);
};

export const isLoggedIn = () => Boolean(getToken());

// ── Generic fetcher (used by SWR) ──────────────────────────────
export const fetcher = async (url: string): Promise<any> => {
  const res = await axiosClient.get(url);
  return res as any;
};

// ================================================================
// AUTH
// ================================================================
export const authApi = {
  login: async (username: string, password: string): Promise<{ token: string; id: number; username?: string; isHost?: boolean }> => {
    return axiosClient.post(API_ENDPOINTS.LOGIN, { Username: username, PasswordHash: password });
  },

  register: async (username: string, email: string, password: string, isHost: boolean = false) => {
    return axiosClient.post(API_ENDPOINTS.REGISTER, { Username: username, Email: email, PasswordHash: password, IsHost: isHost });
  },
};

// ================================================================
// USERS / PROFILE
// ================================================================
export const userApi = {
  getProfile: async (userId: number) => {
    return axiosClient.get(API_ENDPOINTS.USER_BY_ID(userId));
  },

  searchUsers: async (q: string) => {
    return axiosClient.get(`${API_ENDPOINTS.SEARCH_USERS}?q=${encodeURIComponent(q)}`);
  },

  getUserByUsername: async (username: string) => {
    try {
      return await axiosClient.get(API_ENDPOINTS.USER_BY_USERNAME(username));
    } catch {
      return null;
    }
  },

  updateProfile: async (body: { FullName?: string; Email?: string; Bio?: string; Gender?: string; Username?: string }) => {
    return axiosClient.put(API_ENDPOINTS.PROFILE, body);
  },

  uploadAvatar: async (file: File) => {
    const form = new FormData();
    form.append('imageFile', file);
    return axiosClient.post(API_ENDPOINTS.UPLOAD_AVATAR, form, {
      headers: { 'Content-Type': 'multipart/form-data' }
    });
  },

  changePassword: async (OldPassword: string, NewPassword: string) => {
    return axiosClient.put(API_ENDPOINTS.CHANGE_PASSWORD, { OldPassword, NewPassword });
  },

  toggleFollow: async (targetUserId: number): Promise<{ isFollowing: boolean }> => {
    return axiosClient.post(API_ENDPOINTS.TOGGLE_FOLLOW(targetUserId));
  },
};

// ================================================================
// POSTS / FEED
// ================================================================
export const postApi = {
  getSharedItinerary: (postId: number) => axiosClient.get(`/posts/${postId}/itinerary`),
  copySharedItinerary: (postId: number, data: { title?: string; startDate: string }) =>
    axiosClient.post<{ newItineraryId: number }>(`/posts/${postId}/itinerary/copy`, data),
  getFeed: async () => {
    return axiosClient.get(API_ENDPOINTS.FEED);
  },

  createPost: async (content: string, imageFiles?: File[], itineraryId?: number, locationId?: number) => {
    const form = new FormData();
    form.append('Content', content);
    if (itineraryId) form.append('ItineraryId', String(itineraryId));
    if (locationId) form.append('LocationId', String(locationId));
    if (imageFiles && imageFiles.length > 0) {
      imageFiles.forEach(file => form.append('ImageFiles', file));
    }

    return axiosClient.post(API_ENDPOINTS.POSTS, form, {
      headers: { 'Content-Type': 'multipart/form-data' }
    });
  },

  updatePost: async (postId: number, content: string) => {
    return axiosClient.put(API_ENDPOINTS.POST_BY_ID(postId), { Content: content });
  },

  deletePost: async (postId: number) => {
    return axiosClient.delete(API_ENDPOINTS.POST_BY_ID(postId));
  },

  toggleLike: async (postId: number) => {
    return axiosClient.post(API_ENDPOINTS.TOGGLE_LIKE_POST(postId));
  },

  toggleSave: async (postId: number) => {
    return axiosClient.post(API_ENDPOINTS.TOGGLE_SAVE_POST(postId));
  },

  getComments: async (postId: number, page: number = 1, pageSize: number = 10) => {
    return axiosClient.get(`${API_ENDPOINTS.POST_COMMENTS(postId)}?page=${page}&pageSize=${pageSize}`);
  },

  updateComment: async (commentId: number, content: string) => {
    return axiosClient.put(API_ENDPOINTS.COMMENT_BY_ID(commentId), { Content: content });
  },

  addComment: async (postId: number, content: string, parentCommentId?: number) => {
    return axiosClient.post(API_ENDPOINTS.POST_COMMENTS(postId), { Content: content, ParentCommentId: parentCommentId });
  },

  toggleLikeComment: async (commentId: number) => {
    return axiosClient.post(API_ENDPOINTS.TOGGLE_LIKE_COMMENT(commentId));
  },

  deleteComment: async (commentId: number) => {
    return axiosClient.delete(API_ENDPOINTS.COMMENT_BY_ID(commentId));
  },
};

// ================================================================
// ITINERARIES
// ================================================================
export const itineraryApi = {
  getAll: async (isTemplate = false) => {
    return axiosClient.get(`${API_ENDPOINTS.ITINERARIES}${isTemplate ? '?isTemplate=true' : ''}`);
  },

  create: async (title: string, provinceCode: string) => {
    return axiosClient.post(API_ENDPOINTS.ITINERARIES, { Title: title, ProvinceCode: provinceCode });
  },

  update: async (id: number, payload: any) => {
    return axiosClient.put(API_ENDPOINTS.ITINERARY_BY_ID(id), payload);
  },

  delete: async (id: number) => {
    return axiosClient.delete(API_ENDPOINTS.ITINERARY_BY_ID(id));
  },

  clone: async (id: number, payload?: { title?: string, startDate?: string | null, includeExpenses?: boolean }) => {
    return axiosClient.post(API_ENDPOINTS.CLONE_ITINERARY(id), payload ?? {});
  },

  getInvitations: async () => {
    try {
      return await axiosClient.get(API_ENDPOINTS.MY_INVITATIONS);
    } catch {
      return [] as any;
    }
  },

  acceptInvitation: async (itineraryId: number) => {
    return axiosClient.put(API_ENDPOINTS.ACCEPT_INVITATION(itineraryId));
  },

  declineInvitation: async (itineraryId: number) => {
    return axiosClient.put(API_ENDPOINTS.DECLINE_INVITATION(itineraryId));
  },

  getDetail: async (id: number) => {
    return axiosClient.get(API_ENDPOINTS.ITINERARY_BY_ID(id));
  },

  getFullDetail: async (id: number) => {
    return axiosClient.get(API_ENDPOINTS.ITINERARY_FULL(id));
  },

  sendChat: async (id: number, message: string) => {
    return axiosClient.post(API_ENDPOINTS.ITINERARY_CHAT(id), { Message: message });
  },

  optimize: async (id: number, lat: number = 16.0594, lon: number = 108.2166) => {
    return axiosClient.post(`${API_ENDPOINTS.OPTIMIZE_ITINERARY(id)}?lat=${lat}&lon=${lon}`);
  },

  applyOptimized: async (id: number, optimizedData: any) => {
    return axiosClient.post(API_ENDPOINTS.APPLY_OPTIMIZED(id), { OptimizedData: optimizedData });
  },
};

// ================================================================
// ITINERARY DAYS
// ================================================================
export const dayApi = {
  getByItinerary: async (itineraryId: number) => {
    try {
      return await axiosClient.get(API_ENDPOINTS.DAYS_BY_ITINERARY(itineraryId));
    } catch (err: any) {
      if (err.response?.status === 404) return [] as any;
      throw err;
    }
  },

  create: async (itineraryId: number, date: string) => {
    return axiosClient.post(API_ENDPOINTS.ITINERARY_DAYS, { ItineraryId: itineraryId, DayNumber: 1, Date: date });
  },

  generate: async (itineraryId: number, numberOfDays: number, startDate: string) => {
    return axiosClient.post(API_ENDPOINTS.GENERATE_DAYS, { ItineraryId: itineraryId, NumberOfDays: numberOfDays, StartDate: startDate });
  },

  delete: async (dayId: number) => {
    return axiosClient.delete(API_ENDPOINTS.DAY_BY_ID(dayId));
  },

  update: async (dayId: number, dayNumber: number, startDate: string) => {
    return axiosClient.put(API_ENDPOINTS.DAY_BY_ID(dayId), { DayNumber: dayNumber, StartDate: startDate });
  },
};

// ================================================================
// ITINERARY DESTINATIONS
// ================================================================
export const destinationApi = {
  getByDay: async (dayId: number) => {
    try {
      return await axiosClient.get(API_ENDPOINTS.DESTINATIONS_BY_DAY(dayId));
    } catch (err: any) {
      if (err.response?.status === 404) return [] as any;
      throw err;
    }
  },

  create: async (dayId: number, locationName: string, arrivalTime: string, visitOrder: number, address?: string, lat?: number, lng?: number, durationMinutes?: number, catalogLocationId?: number) => {
    return axiosClient.post(API_ENDPOINTS.ITINERARY_DESTINATIONS, {
      ItineraryDayId: dayId,
      CatalogLocationId: catalogLocationId,
      DurationMinutes: durationMinutes,
      LocationName: locationName,
      ExpectedArrivalTime: arrivalTime,
      VisitOrder: visitOrder,
      Address: address,
      Latitude: lat,
      Longitude: lng
    });
  },

  update: async (destId: number, locationName: string, arrivalTime: string, visitOrder: number, address?: string, lat?: number, lng?: number, durationMinutes?: number, catalogLocationId?: number) => {
    return axiosClient.put(API_ENDPOINTS.DESTINATION_BY_ID(destId), { 
      CatalogLocationId: catalogLocationId,
      LocationName: locationName, 
      DurationMinutes: durationMinutes,
      ExpectedArrivalTime: arrivalTime, 
      VisitOrder: visitOrder,
      Address: address,
      Latitude: lat,
      Longitude: lng
    });
  },

  delete: async (destId: number) => {
    return axiosClient.delete(API_ENDPOINTS.DESTINATION_BY_ID(destId));
  },
};

// ================================================================
// MEMBERS
// ================================================================
export const memberApi = {
  invite: async (itineraryId: number, invitee: number | string) => {
    const target = typeof invitee === 'number'
      ? { InviteeUserId: invitee }
      : { InviteeIdOrUsername: invitee.trim() };
    return axiosClient.post(API_ENDPOINTS.INVITE_MEMBER, { ItineraryId: itineraryId, ...target });
  },

  kick: async (itineraryId: number, targetUserId: number) => {
    return axiosClient.delete(API_ENDPOINTS.KICK_MEMBER(itineraryId, targetUserId));
  },

  promote: async (itineraryId: number, targetUserId: number) => {
    return axiosClient.put(API_ENDPOINTS.PROMOTE_MEMBER(itineraryId, targetUserId));
  },

  demote: async (itineraryId: number, targetUserId: number) => {
    return axiosClient.put(API_ENDPOINTS.DEMOTE_MEMBER(itineraryId, targetUserId));
  },
};

// ================================================================
// LOCATIONS
// ================================================================
export const locationApi = {
  search: async (query: string): Promise<{ locationId: number; name: string; address: string }[]> => {
    if (!query.trim()) return [];
    try {
      return await axiosClient.get(`${API_ENDPOINTS.SEARCH_LOCATIONS}?query=${encodeURIComponent(query)}`);
    } catch {
      return [] as any;
    }
  },
};

// ================================================================
// EXPENSES
// ================================================================
export const expenseApi = {
  getAll: async () => {
    return axiosClient.get(API_ENDPOINTS.EXPENSES);
  },

  create: async (itineraryId: number, description: string, amount: number, expenseDate: string) => {
    return axiosClient.post(API_ENDPOINTS.EXPENSES, { ItineraryId: itineraryId, Description: description, Amount: amount, ExpenseDate: expenseDate });
  },

  delete: async (expenseId: number) => {
    return axiosClient.delete(API_ENDPOINTS.EXPENSE_BY_ID(expenseId));
  },

  getSplitsSummary: async (itineraryId: number) => {
    return axiosClient.get(API_ENDPOINTS.EXPENSES_SUMMARY(itineraryId));
  },
};

// ================================================================
// AI PLANNER
// ================================================================
export const aiItineraryApi = {
  previewCandidate: (plan: any, dayNumber: number, destinationIndex: number, candidate: { provider: string; catalogId: number | null; sourceUrl: string }) =>
    axiosClient.post('/AiItinerary/candidate-preview', { plan, dayNumber, destinationIndex, provider: candidate.provider, catalogId: candidate.catalogId, sourceUrl: candidate.sourceUrl }),
  applyCandidate: (previewId: string, plan: any) => axiosClient.post('/AiItinerary/candidate-apply', { previewId, plan }),
  generate: async (destination: string, numberOfDays: number, numberOfPeople: number, budget?: number, preferences?: string, transport = 'taxi', pace = 'balanced', arrivalTime = '06:00', departureTime = '21:00', stayArea = 'center', accommodation = '', stayDetails: { ProvinceCode?: string; AccommodationCatalogId?: number; ArrivalCatalogId?: number; DepartureCatalogId?: number; StartDate?: string; ArrivalPlace?: string; DeparturePlace?: string; CheckInTime?: string; CheckOutTime?: string; CanStoreLuggage?: boolean | null; AccommodationGooglePlaceId?: string; ArrivalGooglePlaceId?: string; DepartureGooglePlaceId?: string } = {}) => {
    return axiosClient.post(API_ENDPOINTS.AI_GENERATE, { Destination: destination, NumberOfDays: numberOfDays, NumberOfPeople: numberOfPeople, Budget: budget, Preferences: preferences, Transport: transport, Pace: pace, ArrivalTime: arrivalTime, DepartureTime: departureTime, StayArea: stayArea, Accommodation: accommodation, ...stayDetails });
  },

  save: async (ownerId: number, generatedData: any, startDate?: string, saveRequestId?: string): Promise<{ itineraryId: number; replayed?: boolean }> => {
    return axiosClient.post(API_ENDPOINTS.AI_SAVE, { OwnerId: ownerId, GeneratedData: generatedData, StartDate: startDate, SaveRequestId: saveRequestId }, { timeout: 60_000 });
  }
};

// ================================================================
// NOTIFICATIONS
// ================================================================
export const notificationApi = {
  getMyNotifications: async () => {
    return axiosClient.get(API_ENDPOINTS.NOTIFICATIONS);
  },
  markAsRead: async (id: number) => {
    return axiosClient.put(API_ENDPOINTS.MARK_READ(id));
  },
  markAllAsRead: async () => {
    return axiosClient.put(API_ENDPOINTS.MARK_ALL_READ);
  }
};

// ================================================================
// PROPERTIES (HOST)
// ================================================================
export const propertyApi = {
  getHostProperties: async () => {
    return axiosClient.get(API_ENDPOINTS.HOST_PROPERTIES);
  },
  createProperty: async (propertyFormData: FormData) => {
    return axiosClient.post(API_ENDPOINTS.PROPERTIES, propertyFormData, {
      headers: { 'Content-Type': 'multipart/form-data' }
    });
  },
  updateProperty: async (id: number | string, propertyFormData: FormData) => {
    return axiosClient.put(API_ENDPOINTS.PROPERTY_BY_ID(id), propertyFormData, {
      headers: { 'Content-Type': 'multipart/form-data' }
    });
  },
  togglePropertyStatus: async (id: number | string) => {
    return axiosClient.patch(API_ENDPOINTS.TOGGLE_PROPERTY_STATUS(id));
  },
};

// ================================================================
// BOOKINGS (HOST)
// ================================================================
export const bookingApi = {
  getMyBookings: async () => {
    return axiosClient.get(API_ENDPOINTS.MY_BOOKINGS);
  },
  getHostTransactions: async () => {
    return axiosClient.get(API_ENDPOINTS.HOST_TRANSACTIONS);
  },
  getHostRevenue: async () => {
    return axiosClient.get(API_ENDPOINTS.HOST_REVENUE);
  },
};
