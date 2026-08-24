import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, debounceTime, distinctUntilChanged, map, switchMap } from 'rxjs';
import { PaginaDe, Produto } from '../nucleo/modelos';

@Injectable({ providedIn: 'root' })
export class ServicoDeProdutos {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/estoque/produtos';

  listar(busca = '', pagina = 1, tamanho = 20): Observable<PaginaDe<Produto>> {
    let params = new HttpParams()
      .set('pagina', pagina)
      .set('tamanho', tamanho);

    if (busca.trim()) {
      params = params.set('busca', busca.trim());
    }

    return this.http.get<PaginaDe<Produto>>(this.base, { params });
  }

  obter(id: string): Observable<Produto> {
    return this.http.get<Produto>(`${this.base}/${id}`);
  }

  criar(dados: { codigo: string; descricao: string; saldo: number }): Observable<Produto> {
    return this.http.post<Produto>(this.base, dados);
  }

  atualizar(id: string, dados: { descricao: string }): Observable<Produto> {
    return this.http.put<Produto>(`${this.base}/${id}`, dados);
  }

  excluir(id: string): Observable<void> {
    return this.http.delete<void>(`${this.base}/${id}`);
  }

  /**
   * Busca reativa para o campo de autocomplete da nota.
   *
   * debounceTime  — não dispara a cada tecla.
   * distinctUntil — ignora reemissões do mesmo termo (ex.: digitar e apagar).
   * switchMap     — cancela a requisição anterior; sem ele, uma resposta lenta
   *                 de "par" poderia chegar depois de "parafuso" e sobrescrever
   *                 a lista com o resultado errado.
   */
  buscarPorTermo(termo$: Observable<string>): Observable<Produto[]> {
    return termo$.pipe(
      debounceTime(300),
      distinctUntilChanged(),
      switchMap((termo) => this.listar(termo, 1, 20)),
      map((pagina) => pagina.itens),
    );
  }
}
