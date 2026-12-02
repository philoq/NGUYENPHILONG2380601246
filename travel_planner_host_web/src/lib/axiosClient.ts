import axios, { AxiosRequestConfig } from 'axios';
import Cookies from 'js-cookie';
import toast from 'react-hot-toast';
import { APP_COOKIES, APP_ROUTES, APP_MESSAGES } from '@/constants/AppConstants';

export const BASE_URL = process.env.NEXT_PUBLIC_API_URL ?? 'http://localhost:5004/api';

const axiosClient = axios.create({
  baseURL: BASE_URL,
  headers: {
    'Content-Type': 'application/json',
  },
});

axiosClient.interceptors.request.use((config) => {
  const token = Cookies.get(APP_COOKIES.TOKEN);
  if (token && config.headers) {
    config.headers.Authorization = `Bearer ${token}`;
  }
  return config;
});

axiosClient.interceptors.response.use(
  (response) => {
    // Tự động trả về data, bỏ qua vỏ response của Axios
    return response.data;
  },
  (error) => {
    // Bắt lỗi toàn cục
    if (error.response) {
      const status = error.response.status;
      const isAuthRequest = /\/users\/(?:login|register)\/?(?:\?|$)/i.test(error.config?.url || '');
      // Backend (GlobalExceptionMiddleware) của chúng ta trả về dạng { message: "..." }
      const message = error.response.data?.message || APP_MESSAGES.ERRORS.UNKNOWN;

      if (isAuthRequest && (status === 401 || status === 403)) {
        // The auth form displays the API error; this is not an expired session or a permission failure.
      } else if (status === 401) {
        toast.error(APP_MESSAGES.ERRORS.SESSION_EXPIRED);
        Cookies.remove(APP_COOKIES.TOKEN);
        Cookies.remove(APP_COOKIES.USER_ID);
        Cookies.remove(APP_COOKIES.USERNAME);
        Cookies.remove(APP_COOKIES.IS_HOST);
        
        // Tránh redirect liên tục nếu đang ở trang login
        if (typeof window !== 'undefined' && window.location.pathname !== APP_ROUTES.LOGIN) {
          window.location.href = APP_ROUTES.LOGIN;
        }
      } else if (status === 403) {
        toast.error(APP_MESSAGES.ERRORS.UNAUTHORIZED);
      } else if (status >= 500) {
        toast.error(APP_MESSAGES.ERRORS.SERVER_ERROR);
      } else {
        // Đối với mã 400 BadRequest hoặc 404 NotFound, vẫn cho phép Component tự hiển thị Toast hoặc xử lý form
        // Component có thể catch(err) và lấy err.response.data.message
      }
    } else {
      toast.error(APP_MESSAGES.ERRORS.NETWORK);
    }
    // Trả về Error object chứa message từ backend để các Component dễ dàng catch(err) và hiển thị
    const errorMessage = error.response?.data?.message || error.message || APP_MESSAGES.ERRORS.UNKNOWN;
    return Promise.reject(new Error(errorMessage));
  }
);

export default axiosClient;

declare module 'axios' {
  export interface AxiosInstance {
    request<T = any, R = T, D = any>(config: AxiosRequestConfig<D>): Promise<R>;
    get<T = any, R = T, D = any>(url: string, config?: AxiosRequestConfig<D>): Promise<R>;
    delete<T = any, R = T, D = any>(url: string, config?: AxiosRequestConfig<D>): Promise<R>;
    head<T = any, R = T, D = any>(url: string, config?: AxiosRequestConfig<D>): Promise<R>;
    options<T = any, R = T, D = any>(url: string, config?: AxiosRequestConfig<D>): Promise<R>;
    post<T = any, R = T, D = any>(url: string, data?: D, config?: AxiosRequestConfig<D>): Promise<R>;
    put<T = any, R = T, D = any>(url: string, data?: D, config?: AxiosRequestConfig<D>): Promise<R>;
    patch<T = any, R = T, D = any>(url: string, data?: D, config?: AxiosRequestConfig<D>): Promise<R>;
  }
}
