import { Component, inject } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Produto } from '../nucleo/modelos';

@Component({
  selector: 'app-dialogo-de-produto',
  imports: [
    ReactiveFormsModule, MatDialogModule, MatFormFieldModule,
    MatInputModule, MatButtonModule,
  ],
  templateUrl: './dialogo-de-produto.html',
})
export class DialogoDeProduto {
  private readonly fb = inject(FormBuilder);
  private readonly referencia = inject(MatDialogRef<DialogoDeProduto>);

  readonly produto = inject<Produto | null>(MAT_DIALOG_DATA);
  readonly ehEdicao = this.produto !== null;

  readonly formulario = this.fb.nonNullable.group({
    codigo: [
      { value: this.produto?.codigo ?? '', disabled: this.ehEdicao },
      [Validators.required, Validators.maxLength(50)],
    ],
    descricao: [
      this.produto?.descricao ?? '',
      [Validators.required, Validators.maxLength(200)],
    ],
    saldo: [
      { value: this.produto?.saldo ?? 0, disabled: this.ehEdicao },
      [Validators.required, Validators.min(0)],
    ],
  });

  confirmar(): void {
    if (this.formulario.invalid) {
      this.formulario.markAllAsTouched();
      return;
    }
    this.referencia.close(this.formulario.getRawValue());
  }

  cancelar(): void {
    this.referencia.close(null);
  }
}
