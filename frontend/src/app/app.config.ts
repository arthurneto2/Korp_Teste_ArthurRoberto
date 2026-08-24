import { registerLocaleData } from '@angular/common';
import localePt from '@angular/common/locales/pt';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { ApplicationConfig, LOCALE_ID, provideBrowserGlobalErrorListeners } from '@angular/core';
import { MatPaginatorIntl } from '@angular/material/paginator';
import { provideRouter } from '@angular/router';
import { PaginadorEmPortugues } from './nucleo/paginador-em-portugues';
import { routes } from './app.routes';
import { interceptorDeCarregamento } from './nucleo/interceptor-de-carregamento';
import { interceptorDeCorrelationId } from './nucleo/interceptor-de-correlation-id';
import { interceptorDeErro } from './nucleo/interceptor-de-erro';

// Datas, números e rótulos do Material seguem o idioma da aplicação.
registerLocaleData(localePt);

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes),
    { provide: LOCALE_ID, useValue: 'pt-BR' },
    { provide: MatPaginatorIntl, useClass: PaginadorEmPortugues },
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
