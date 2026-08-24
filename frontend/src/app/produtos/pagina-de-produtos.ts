import {
  AfterViewInit, Component, DestroyRef, OnDestroy, OnInit, ViewChild, inject, signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatPaginator, MatPaginatorModule } from '@angular/material/paginator';
import { MatSort, MatSortModule } from '@angular/material/sort';
import { MatTableDataSource, MatTableModule } from '@angular/material/table';
import { MatTooltipModule } from '@angular/material/tooltip';
import { Subject, debounceTime, distinctUntilChanged, switchMap } from 'rxjs';
import { ErroDaApi } from '../nucleo/erro-da-api';
import { Produto } from '../nucleo/modelos';
import { ServicoDeNotificacao } from '../nucleo/servico-de-notificacao';
import { DialogoDeProduto } from './dialogo-de-produto';
import { ServicoDeProdutos } from './servico-de-produtos';

@Component({
  selector: 'app-pagina-de-produtos',
  imports: [
    MatTableModule, MatSortModule, MatPaginatorModule, MatFormFieldModule,
    MatInputModule, MatButtonModule, MatIconModule, MatDialogModule, MatTooltipModule,
  ],
  templateUrl: './pagina-de-produtos.html',
  styleUrl: './pagina-de-produtos.scss',
})
export class PaginaDeProdutos implements OnInit, AfterViewInit, OnDestroy {
  private readonly servico = inject(ServicoDeProdutos);
  private readonly dialogo = inject(MatDialog);
  private readonly notificacao = inject(ServicoDeNotificacao);

  // Capturado no campo, não em ngOnInit: takeUntilDestroyed() só encontra o
  // DestroyRef sozinho dentro do contexto de injeção, que ngOnInit não é.
  private readonly destruicao = inject(DestroyRef);

  /** Subject da busca: encerrado explicitamente em ngOnDestroy. */
  private readonly termoDeBusca = new Subject<string>();

  readonly colunas = ['codigo', 'descricao', 'saldo', 'acoes'];
  readonly fonte = new MatTableDataSource<Produto>([]);
  readonly carregado = signal(false);

  @ViewChild(MatSort) private ordenacao!: MatSort;
  @ViewChild(MatPaginator) private paginador!: MatPaginator;

  /**
   * ngOnInit e não o construtor: o construtor deve apenas injetar dependências.
   * Efeito colateral em construtor dificulta teste e viola a expectativa do
   * ciclo de vida do Angular.
   */
  ngOnInit(): void {
    this.carregar();

    this.termoDeBusca
      .pipe(
        debounceTime(300),
        distinctUntilChanged(),
        switchMap((termo) => this.servico.listar(termo, 1, 100)),
        takeUntilDestroyed(this.destruicao),
      )
      .subscribe({
        next: (pagina) => (this.fonte.data = pagina.itens),
        error: (erro: ErroDaApi) => this.notificacao.erro(erro),
      });
  }

  /**
   * ngAfterViewInit: só aqui os @ViewChild estão resolvidos. Ligar o sort no
   * ngOnInit resultaria em undefined.
   */
  ngAfterViewInit(): void {
    this.fonte.sort = this.ordenacao;
    this.fonte.paginator = this.paginador;
  }

  ngOnDestroy(): void {
    this.termoDeBusca.complete();
  }

  aoBuscar(evento: Event): void {
    this.termoDeBusca.next((evento.target as HTMLInputElement).value);
  }

  abrirCadastro(): void {
    this.dialogo
      .open(DialogoDeProduto, { data: null, width: '480px' })
      .afterClosed()
      .subscribe((dados) => {
        if (!dados) return;
        this.servico.criar(dados).subscribe({
          next: () => {
            this.notificacao.sucesso('Produto cadastrado.');
            this.carregar();
          },
          error: (erro: ErroDaApi) => this.notificacao.erro(erro),
        });
      });
  }

  abrirEdicao(produto: Produto): void {
    this.dialogo
      .open(DialogoDeProduto, { data: produto, width: '480px' })
      .afterClosed()
      .subscribe((dados) => {
        if (!dados) return;
        this.servico.atualizar(produto.id, { descricao: dados.descricao }).subscribe({
          next: () => {
            this.notificacao.sucesso('Produto atualizado.');
            this.carregar();
          },
          error: (erro: ErroDaApi) => this.notificacao.erro(erro),
        });
      });
  }

  excluir(produto: Produto): void {
    this.servico.excluir(produto.id).subscribe({
      next: () => {
        this.notificacao.sucesso('Produto excluído.');
        this.carregar();
      },
      error: (erro: ErroDaApi) => this.notificacao.erro(erro),
    });
  }

  private carregar(): void {
    this.servico.listar('', 1, 100).subscribe({
      next: (pagina) => {
        this.fonte.data = pagina.itens;
        this.carregado.set(true);
      },
      error: (erro: ErroDaApi) => {
        this.carregado.set(true);
        this.notificacao.erro(erro);
      },
    });
  }
}
