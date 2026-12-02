export interface User {
  userId: number
  username: string
  email?: string
  fullName?: string
  bio?: string
  gender?: string
  avatarUrl?: string
  postCount?: number
  followerCount?: number
  followingCount?: number
  isFollowing?: boolean
  posts?: Post[]
}

export interface Post {
  postId: number
  content: string
  imageUrl?: string
  createdAt: string
  authorId?: number
  userId?: number
  authorName?: string
  authorAvatarUrl?: string
  username?: string
  images?: string[]
  locationName?: string | null
  likeCount: number
  commentCount: number
  isLikedByMe: boolean
  isSavedByMe?: boolean
  itinerarySnapshot?: ItinerarySnapshot
  isItineraryDeleted?: boolean
}

export interface ItinerarySnapshot {
  itineraryId: number
  title: string
  totalDays?: number
  memberCount?: number
  totalSpent?: number
}

export interface Comment {
  commentId: number
  content: string
  userId: number
  username: string
  avatarUrl?: string
  createdAt: string
  parentCommentId?: number
  likeCount?: number
  isLikedByMe?: boolean
  replies?: Comment[]
}

export interface Itinerary {
  isPublic?: boolean | null
  provinceCode?: string | null
  itineraryId: number
  title: string
  ownerId?: number
  totalDays?: number
  memberCount?: number
  isTemplate?: boolean
  createdAt?: string
  status?: string
  itineraryMembers?: any[]
  startDate?: string
  endDate?: string
}

export interface Invitation {
  itineraryId: number
  itineraryTitle: string
  inviterName: string
}

// â”€â”€ Day & Destination â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
export interface ItineraryDay {
  dayId: number
  itineraryId: number
  dayNumber: number
  date: string           // "2024-06-15"
  destinations?: Destination[]
}

export interface Destination {
  costEstimation?: number | null
  durationMinutes?: number | null
  activityType?: string | null
  isCancelled?: boolean
  openingHoursStatus?: string | null
  notes?: string | null
  destinationId: number
  dayId: number
  visitOrder: number
  expectedArrivalTime: string   // "08:00:00"
  location?: {
    locationId: number
    name: string
    address?: string
    latitude?: number
    longitude?: number
  }
}

// â”€â”€ Member â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
export interface Member {
  memberId?: number
  itineraryId: number
  userId: number
  username?: string
  role: 'Owner' | 'Deputy' | 'Member'
  status: 'Pending' | 'Accepted'
  joinedAt?: string
  user?: User
}

// â”€â”€ Location suggestion â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
export interface LocationSuggestion {
  locationId: number | string
  name: string
  address: string
  latitude?: number
  longitude?: number
}

// â”€â”€ Expense â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
export interface ExpenseSplit {
  splitId?: number
  expenseId?: number
  owedByUserId: number
  amount: number
}

export interface Expense {
  isStayBookingCancelled?: boolean
  expenseId: number
  itineraryId: number
  paidByUserId: number
  description: string
  amount: number
  date: string
  createdAt?: string
  expenseSplits?: ExpenseSplit[]
}

// â”€â”€ Notification â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€
export interface Notification {
  notificationId: number
  userId: number
  content: string
  type?: string
  relatedId?: number
  isRead: boolean
  createdAt: string
}// ©¤©¤ Property ©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤
export interface PropertyImage {
  imageId: number;
  imageUrl: string;
  isPrimary?: boolean;
}

export interface Property {
  propertyId: number;
  hostId: number;
  name: string;
  description?: string;
  address: string;
  latitude: number;
  longitude: number;
  pricePerNight: number;
  propertyType: string;
  maxGuests: number;
  bedrooms: number;
  beds: number;
  bathrooms: number;
  area: number;
  checkInTime: string;
  checkOutTime: string;
  amenities?: string;
  isActive: boolean;
  depositPercentage: number;
  isFreeCancellation: boolean;
  totalRooms: number;
  availableRooms?: number;
  createdAt?: string;
  propertyImages?: PropertyImage[];
}

// ©¤©¤ Booking ©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤
export interface Booking {
  bookingId: number;
  itineraryId?: number;
  userId: number;
  propertyId: number;
  checkInDate: string;
  checkOutDate: string;
  totalPrice: number;
  status: string; // 'Pending', 'Confirmed', 'Cancelled'
  createdAt: string;
  property?: Property;
  user?: User;
}

// ©¤©¤ Chat ©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤©¤
export interface ChatMessage {
  id: number;
  userId: number | null;
  username: string;
  message: string;
  createdAt: string;
}
