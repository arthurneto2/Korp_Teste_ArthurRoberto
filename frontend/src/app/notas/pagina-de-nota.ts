import {
  AfterViewInit, Component, ElementRef, OnInit, ViewChild, inject, signal,
} from '@angular/core';
import {
  FormArray, FormBuilder, FormControl, FormGroup, ReactiveFormsModule, Validators,
} from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { forkJoin, of } from 'rxjs';
import { ErroDaApi } from '../nucleo/erro-da-api';
import { Nota, Produto } from '../nucleo/modelos';
import { ServicoDeNotificacao } from '../nucleo/servico-de-notificacao';
import { ServicoDeProdutos } from '../produtos/servico-de-produtos';
import { BotaoDeImpressao } from './botao-de-impressao';
import { LinhaDeItem } from './linha-de-item';
import { ServicoDeNotas } from './servico-de-notas';

/** Uma linha do FormArray. Nomear o tipo mantém o formulário tipado ponta a ponta. */
type GrupoDeItem = FormGroup<{
  produtoId: FormControl<string>;
  quantidade: FormControl<number>;
}>;

@Component({
  selector: 'app-pagina-de-nota',
  imports: [
    ReactiveFormsModule, RouterLink, MatCardModule, MatFormFieldModule,
    MatInputModule, MatSelectModule, MatButtonModule, MatIconModule,
    LinhaDeItem, BotaoDeImpressao,
  ],
  templateUrl: './pagina-de-nota.html',
  styleUrl: './pagina-de-nota.scss',
})
export class PaginaDeNota implements OnInit, AfterViewInit {
  private readonly fb = inject(FormBuilder);
  private readonly servicoDeNotas = inject(ServicoDeNotas);
  private readonly servicoDeProdutos = inject(ServicoDeProdutos);
  private readonly notificacao = inject(ServicoDeNotificacao);
  private readonly rota = inject(ActivatedRoute);
  private readonly roteador = inject(Router);

  readonly nota = signal<Nota | null>(null);
  readonly produtos = signal<Produto[]>([]);
  readonly carregado = signal(false);

  // read: ElementRef porque a referência aponta para o <mat-select>, e o que
  // precisamos aqui é do elemento do DOM, não da instância do componente.
  @ViewChild('primeiroCampo', { read: ElementRef })
  private primeiroCampo?: ElementRef<HTMLElement>;

  /** FormArray: os itens da nota crescem e encolhem dinamicamente. */
  readonly formulario = this.fb.nonNullable.group({
    itens: this.fb.nonNullable.array<GrupoDeItem>([]),
  });

  get itens(): FormArray<GrupoDeItem> {
    return this.formulario.controls.itens;
  }

  get somenteLeitura(): boolean {
    const status = this.nota()?.status;
    return status === 'Fechada' || status === 'Processando';
  }

  ngOnInit(): void {
    const id = this.rota.snapshot.paramMap.get('id');

    // forkJoin: catálogo e nota carregam em paralelo e a tela renderiza uma
    // única vez, em vez de piscar duas.
    forkJoin({
      catalogo: this.servicoDeProdutos.listar('', 1, 500),
      nota: id ? this.servicoDeNotas.obter(id) : of(null),
    }).subscribe({
      next: ({ catalogo, nota }) => {
        this.produtos.set(catalogo.itens);
        this.aplicarNota(nota);
        this.carregado.set(true);
        this.focarPrimeiroCampo();
      },
      error: (erro: ErroDaApi) => {
        this.notificacao.erro(erro);
        this.carregarSomenteANota(id);
      },
    });
  }

  /**
   * Modo degradado: o catálogo vem do Estoque e a nota, do Faturamento. Com o
   * Estoque fora, o forkJoin falha inteiro — mas a nota ainda pode ser exibida.
   * Sem isto, abrir uma nota existente durante a queda mostraria a tela de
   * "Nova nota fiscal", que é simplesmente falso.
   */
  private carregarSomenteANota(id: string | null): void {
    if (!id) {
      this.carregado.set(true);
      return;
    }

    this.servicoDeNotas.obter(id).subscribe({
      next: (nota) => {
        this.aplicarNota(nota);
        this.carregado.set(true);
      },
      error: () => this.carregado.set(true),
    });
  }

  private aplicarNota(nota: Nota | null): void {
    this.nota.set(nota);

    if (!nota) {
      this.adicionarItem();
      return;
    }

    for (const item of nota.itens) {
      this.itens.push(this.criarItem(item.produtoId, item.quantidade));
    }
    if (this.somenteLeitura) this.formulario.disable();
  }

  /**
   * ngAfterViewInit: o elemento só existe depois da primeira renderização.
   * Como o formulário só aparece quando os dados chegam, o foco é tentado
   * também ao fim da carga.
   */
  ngAfterViewInit(): void {
    this.focarPrimeiroCampo();
  }

  private focarPrimeiroCampo(): void {
    queueMicrotask(() => this.primeiroCampo?.nativeElement.focus());
  }

  private criarItem(produtoId = '', quantidade = 1): GrupoDeItem {
    return this.fb.nonNullable.group({
      produtoId: [produtoId, Validators.required],
      quantidade: [quantidade, [Validators.required, Validators.min(1)]],
    });
  }

  adicionarItem(): void {
    this.itens.push(this.criarItem());
  }

  removerItem(indice: number): void {
    this.itens.removeAt(indice);
  }

  produtoDe(indice: number): Produto | null {
    const id = this.itens.at(indice).controls.produtoId.value;
    return this.produtos().find((p) => p.id === id) ?? null;
  }

  quantidadeDe(indice: number): number {
    return Number(this.itens.at(indice).controls.quantidade.value ?? 0);
  }

  /** Impede o mesmo produto em duas linhas — o backend também recusa. */
  produtoJaUsado(produtoId: string, indiceAtual: number): boolean {
    return this.itens.controls.some(
      (controle, indice) =>
        indice !== indiceAtual && controle.controls.produtoId.value === produtoId,
    );
  }

  salvar(): void {
    if (this.formulario.invalid) {
      this.formulario.markAllAsTouched();
      return;
    }

    const itens = this.itens.getRawValue();
    const existente = this.nota();

    const operacao = existente
      ? this.servicoDeNotas.atualizar(existente.id, itens)
      : this.servicoDeNotas.criar(itens);

    operacao.subscribe({
      next: (nota) => {
        this.nota.set(nota);
        this.notificacao.sucesso(`Nota ${nota.numero} salva.`);
        if (!existente) this.roteador.navigate(['/notas', nota.id]);
      },
      error: (erro: ErroDaApi) => this.notificacao.erro(erro),
    });
  }

  aoImprimir(nota: Nota): void {
    this.nota.set(nota);
    this.formulario.disable();
  }
}
