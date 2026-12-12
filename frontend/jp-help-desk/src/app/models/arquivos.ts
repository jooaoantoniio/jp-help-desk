// Transferência de arquivos (Remote Management, Fase 5, parte 5b — ADR-020). Espelha DTOs/Arquivos da API.

/** Item de uma pasta do computador (ou unidade, na raiz). */
export interface ItemPasta {
  nome: string;
  pasta: boolean;
  tamanhoBytes: number | null;
  modificadoEm: string | null;
}

/** Conteúdo de uma pasta. caminho vazio = lista das unidades. */
export interface Pasta {
  caminho: string;
  itens: ItemPasta[];
  itensOmitidos: number;
}

export interface ArquivoEnviado {
  caminho: string;
  tamanhoBytes: number;
  sha256: string;
}

/** 100 MB, nos dois sentidos (a API recusa acima disso). */
export const LIMITE_TRANSFERENCIA_BYTES = 100 * 1024 * 1024;
export const MOTIVO_MINIMO_TRANSFERENCIA = 5;
export const MOTIVO_MAXIMO_TRANSFERENCIA = 500;

/** Um degrau da trilha de pastas ("Este computador > C:\ > Users > ana"). */
export interface ParteCaminho {
  rotulo: string;
  caminho: string;
}

/** Trilha clicável de um caminho do Windows. O primeiro degrau é sempre a lista das unidades. */
export function partesCaminho(caminho: string): ParteCaminho[] {
  const partes: ParteCaminho[] = [{ rotulo: 'Este computador', caminho: '' }];
  const limpo = caminho.trim().replace(/\//g, '\\');
  if (!/^[a-zA-Z]:/.test(limpo)) {
    return partes;
  }

  let atual = `${limpo.slice(0, 2)}\\`;
  partes.push({ rotulo: atual, caminho: atual });
  for (const nome of limpo.slice(2).split('\\').filter((p) => p.length > 0)) {
    atual = juntarCaminho(atual, nome);
    partes.push({ rotulo: nome, caminho: atual });
  }
  return partes;
}

/** Pasta + nome com uma barra só (a raiz "C:\" já termina em barra). */
export function juntarCaminho(pasta: string, nome: string): string {
  return pasta.endsWith('\\') ? `${pasta}${nome}` : `${pasta}\\${nome}`;
}

/** Tamanho legível com vírgula decimal (ex.: "512 B", "1,5 KB", "20,0 MB"). */
export function formatarTamanho(bytes: number): string {
  if (bytes < 1024) {
    return `${bytes} B`;
  }
  const unidades = ['KB', 'MB', 'GB', 'TB'];
  let valor = bytes / 1024;
  let i = 0;
  while (valor >= 1024 && i < unidades.length - 1) {
    valor /= 1024;
    i++;
  }
  return `${valor.toFixed(1).replace('.', ',')} ${unidades[i]}`;
}

/** Pastas que batem com o filtro (sem acento, sem diferença de maiúsculas). */
export function filtrarItens(itens: readonly ItemPasta[], busca: string): ItemPasta[] {
  const termo = normalizar(busca.trim());
  return termo ? itens.filter((i) => normalizar(i.nome).includes(termo)) : [...itens];
}

function normalizar(texto: string): string {
  return texto.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();
}
