import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { catchError, throwError } from 'rxjs';
import { ErroDaApi } from './erro-da-api';

/**
 * Ponto único de tradução de erro HTTP. Nenhum componente faz catchError:
 * eles recebem sempre um ErroDaApi já interpretado.
 */
export const interceptorDeErro: HttpInterceptorFn = (requisicao, proximo) =>
  proximo(requisicao).pipe(
    catchError((resposta: HttpErrorResponse) =>
      throwError(() => ErroDaApi.de(resposta)),
    ),
  );
