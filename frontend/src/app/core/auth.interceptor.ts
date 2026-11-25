import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { AuthService } from './auth.service';

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const token = auth.token();

  // Omitir header en login anónimo
  const isLoginEndpoint = req.url.includes('/api/auth/login');

  let modifiedReq = req;
  if (token && !isLoginEndpoint && req.url.startsWith('/api')) {
    modifiedReq = req.clone({
      setHeaders: {
        Authorization: `Bearer ${token}`
      }
    });
  }

  return next(modifiedReq).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && error.status === 401 && !isLoginEndpoint) {
        // Token expirado o revocado: cerrar sesión
        auth.logout();
      }
      return throwError(() => error);
    })
  );
};
