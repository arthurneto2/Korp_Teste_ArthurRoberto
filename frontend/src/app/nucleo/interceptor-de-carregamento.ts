import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { finalize } from 'rxjs';
import { ServicoDeCarregamento } from './servico-de-carregamento';

export const interceptorDeCarregamento: HttpInterceptorFn = (requisicao, proximo) => {
  const servico = inject(ServicoDeCarregamento);
  servico.iniciar();
  return proximo(requisicao).pipe(finalize(() => servico.encerrar()));
};
