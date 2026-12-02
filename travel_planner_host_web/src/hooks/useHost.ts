import useSWR from 'swr';
import { fetcher } from '@/lib/api';
import { API_ENDPOINTS } from '@/constants/AppConstants';

export const useHostProperties = () => {
  const { data, error, isLoading, mutate } = useSWR<any[]>(
    API_ENDPOINTS.HOST_PROPERTIES,
    fetcher
  );

  return {
    properties: data || [],
    isLoading,
    error,
    refresh: mutate
  };
};

export const useHostBookings = () => {
  const { data, error, isLoading, mutate } = useSWR<any[]>(
    API_ENDPOINTS.MY_BOOKINGS, // Wait, Host uses /Bookings/Host or /Bookings/MyBookings? Let's check api.ts later
    fetcher
  );

  return {
    bookings: data || [],
    isLoading,
    error,
    refresh: mutate
  };
};

export const useHostRevenue = () => {
  const { data, error, isLoading, mutate } = useSWR<any>(
    API_ENDPOINTS.HOST_REVENUE,
    fetcher
  );

  return {
    revenue: data,
    isLoading,
    error,
    refresh: mutate
  };
};
