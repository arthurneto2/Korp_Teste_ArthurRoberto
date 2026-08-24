import { HttpInterceptorFn } from '@angular/common/http';

/**
 * Injeta um identificador por requisição. O mesmo valor aparece nos logs do
 * Faturamento e do Estoque, permitindo seguir uma impressão ponta a ponta.
 */
export const interceptorDeCorrelationId: HttpInterceptorFn = (requisicao, proximo) =>
  proximo(
    requisicao.clone({
      setHeaders: { 'X-Correlation-Id': crypto.randomUUID() },
    }),
  );
