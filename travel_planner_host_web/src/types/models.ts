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
  itineraryId: number
  title: string
  ownerId?: number
  totalDays?: number
  memberCount?: number
  isTemplate?: boolean
  createdAt?: string
  status?: string
}

export interface Invitation {
  itineraryId: number
  itineraryTitle: string
  inviterName: string
}

// ── Day & Destination ─────────────────────────────────────────
export interface ItineraryDay {
  dayId: number
  itineraryId: number
  dayNumber: number
  date: string           // "2024-06-15"
  destinations?: Destination[]
}

export interface Destination {
  durationMinutes?: number | null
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

// ── Member ────────────────────────────────────────────────────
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

// ── Location suggestion ───────────────────────────────────────
export interface LocationSuggestion {
  locationId: number | string
  name: string
  address: string
  latitude?: number
  longitude?: number
}

// ── Expense ───────────────────────────────────────────────────
export interface ExpenseSplit {
  splitId?: number
  expenseId?: number
  owedByUserId: number
  amount: number
}

export interface Expense {
  expenseId: number
  itineraryId: number
  paidByUserId: number
  description: string
  amount: number
  date: string
  createdAt?: string
  expenseSplits?: ExpenseSplit[]
}

// ── Notification ─────────────────────────────────────────────
export interface Notification {
  notificationId: number
  userId: number
  content: string
  type?: string
  relatedId?: number
  isRead: boolean
  createdAt: string
}