import useSWR from 'swr';
import { fetcher } from '@/lib/api';
import { API_ENDPOINTS } from '@/constants/AppConstants';
import { User } from '@/types';

export const useProfile = (userId: number | null) => {
  const { data, error, isLoading, mutate } = useSWR<User>(
    userId ? API_ENDPOINTS.USER_BY_ID(userId) : null,
    fetcher
  );

  return {
    profile: data,
    isLoading,
    error,
    refresh: mutate
  };
};
