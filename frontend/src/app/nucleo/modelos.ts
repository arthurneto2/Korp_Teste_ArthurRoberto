export interface Produto {
  id: string;
  codigo: string;
  descricao: string;
  saldo: number;
}

export type StatusDaNota = 'Aberta' | 'Processando' | 'Fechada';

export interface ItemDeNota {
  produtoId: string;
  produtoCodigo: string;
  produtoDescricao: string;
  quantidade: number;
}

export interface Nota {
  id: string;
  numero: number;
  status: StatusDaNota;
  criadoEm: string;
  impressaEm: string | null;
  itens: ItemDeNota[];
}

export interface PaginaDe<T> {
  itens: T[];
  total: number;
  pagina: number;
  tamanho: number;
}

export interface ImpressaoResultado {
  notaFiscalId: string;
  numero: number;
  status: StatusDaNota;
  impressaEm: string;
  reaproveitada: boolean;
}
