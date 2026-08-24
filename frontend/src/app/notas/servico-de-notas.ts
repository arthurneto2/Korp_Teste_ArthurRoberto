import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { ImpressaoResultado, Nota, PaginaDe, StatusDaNota } from '../nucleo/modelos';

export interface ItemParaEnvio {
  produtoId: string;
  quantidade: number;
}

@Injectable({ providedIn: 'root' })
export class ServicoDeNotas {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/faturamento/notas';

  listar(status: StatusDaNota | '' = '', pagina = 1, tamanho = 20): Observable<PaginaDe<Nota>> {
    let params = new HttpParams().set('pagina', pagina).set('tamanho', tamanho);
    if (status) {
      params = params.set('status', status);
    }
    return this.http.get<PaginaDe<Nota>>(this.base, { params });
  }

  obter(id: string): Observable<Nota> {
    return this.http.get<Nota>(`${this.base}/${id}`);
  }

  criar(itens: ItemParaEnvio[]): Observable<Nota> {
    return this.http.post<Nota>(this.base, { itens });
  }

  atualizar(id: string, itens: ItemParaEnvio[]): Observable<Nota> {
    return this.http.put<Nota>(`${this.base}/${id}`, { itens });
  }

  excluir(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${id}`);
  }

  /**
   * A chave de idempotência é parâmetro, não gerada aqui de propósito: quem
   * decide o que é "a mesma tentativa do usuário" é o componente. Reenviar a
   * mesma chave é o que torna o duplo clique inofensivo.
   */
  imprimir(id: string, chaveDeIdempotencia: string): Observable<ImpressaoResultado> {
    return this.http.post<ImpressaoResultado>(
      `${this.base}/${id}/imprimir`,
      {},
      { headers: { 'Idempotency-Key': chaveDeIdempotencia } },
    );
  }

  urlDoPdf(id: string): string {
    return `${this.base}/${id}/pdf`;
  }
}
