import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideAnimationsAsync } from '@angular/platform-browser/animations/async';
import { provideRouter } from '@angular/router';
import { routes } from './app.routes';
import { interceptorDeCarregamento } from './nucleo/interceptor-de-carregamento';
import { interceptorDeCorrelationId } from './nucleo/interceptor-de-correlation-id';
import { interceptorDeErro } from './nucleo/interceptor-de-erro';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes),
    provideAnimationsAsync(),
    provideHttpClient(
      // Ordem importa: correlation-id primeiro (entra na requisição),
      // erro por último (é o mais externo na volta da resposta).
      withInterceptors([
        interceptorDeCorrelationId,
        interceptorDeCarregamento,
        interceptorDeErro,
      ]),
    ),
  ],
};
