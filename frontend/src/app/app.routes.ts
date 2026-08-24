import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', redirectTo: 'notas', pathMatch: 'full' },
  {
    path: 'produtos',
    title: 'Produtos',
    loadComponent: () =>
      import('./produtos/pagina-de-produtos').then((m) => m.PaginaDeProdutos),
  },
  {
    path: 'notas',
    title: 'Notas fiscais',
    loadComponent: () => import('./notas/pagina-de-notas').then((m) => m.PaginaDeNotas),
  },
  {
    path: 'notas/nova',
    title: 'Nova nota fiscal',
    loadComponent: () => import('./notas/pagina-de-nota').then((m) => m.PaginaDeNota),
  },
  {
    path: 'notas/:id',
    title: 'Nota fiscal',
    loadComponent: () => import('./notas/pagina-de-nota').then((m) => m.PaginaDeNota),
  },
  { path: '**', redirectTo: 'notas' },
];
