import useSWR from 'swr';
import { fetcher } from '@/lib/api';
import { API_ENDPOINTS } from '@/constants/AppConstants';
import { Itinerary, Member, ChatMessage } from '@/types';

export const useItineraries = () => {
  const { data, error, isLoading, mutate } = useSWR<Itinerary[]>(
    API_ENDPOINTS.ITINERARIES,
    fetcher
  );

  return {
    itineraries: data || [],
    isLoading,
    error,
    refresh: mutate
  };
};

export const useItineraryDetail = (id: number | null) => {
  const { data, error, isLoading, mutate } = useSWR<Itinerary>(
    id ? API_ENDPOINTS.ITINERARY_BY_ID(id) : null,
    fetcher
  );

  return {
    itinerary: data,
    isLoading,
    error,
    refresh: mutate
  };
};

export const useItineraryChat = (id: number | null) => {
  const { data, error, isLoading, mutate } = useSWR<ChatMessage[]>(
    id ? API_ENDPOINTS.ITINERARY_CHAT(id) : null,
    fetcher,
    { refreshInterval: 3000 }
  );

  return {
    messages: data || [],
    isLoading,
    error,
    refresh: mutate
  };
};
