// Mouse e teclado do técnico → mensagens do canal de dados "entrada" (Remote Management, Fase 4, parte 3).
// O agente confere tudo de novo (ProtocoloEntrada): aqui só se monta o formato certo.

/** Nome do canal que o agente abre quando a sessão tem controle. */
export const CANAL_ENTRADA = 'entrada';

/** Maior passo de roda que o agente aceita por mensagem (10 "cliques" do Windows). */
export const RODA_MAXIMA = 1200;

export interface PontoNormalizado {
  /** 0 a 1 sobre a imagem do computador (sem as faixas pretas). */
  x: number;
  y: number;
  /** O ponteiro está sobre a imagem (e não nas faixas pretas ou fora do vídeo). */
  dentro: boolean;
}

export interface Caixa {
  left: number;
  top: number;
  width: number;
  height: number;
}

/**
 * Posição do ponteiro sobre a imagem, considerando o `object-fit: contain` do vídeo: quando a proporção
 * do elemento é diferente da tela remota, sobram faixas pretas dos lados ou em cima e embaixo.
 * Fora da imagem, a posição é presa na borda (útil para soltar um arraste fora do vídeo).
 */
export function pontoNoVideo(
  clientX: number,
  clientY: number,
  caixa: Caixa,
  larguraVideo: number,
  alturaVideo: number,
): PontoNormalizado | null {
  if (caixa.width <= 0 || caixa.height <= 0 || larguraVideo <= 0 || alturaVideo <= 0) {
    return null; // vídeo ainda sem imagem
  }
  const escala = Math.min(caixa.width / larguraVideo, caixa.height / alturaVideo);
  const largura = larguraVideo * escala;
  const altura = alturaVideo * escala;
  const esquerda = caixa.left + (caixa.width - largura) / 2;
  const topo = caixa.top + (caixa.height - altura) / 2;

  const fx = (clientX - esquerda) / largura;
  const fy = (clientY - topo) / altura;
  const dentro = fx >= 0 && fx <= 1 && fy >= 0 && fy <= 1;
  return { x: limitar(fx), y: limitar(fy), dentro };
}

function limitar(v: number): number {
  return Math.round(Math.min(1, Math.max(0, v)) * 100000) / 100000;
}

export function mensagemMover(p: PontoNormalizado): string {
  return JSON.stringify({ t: 'm', x: p.x, y: p.y });
}

/** Botão do DOM (0 esquerdo, 1 meio, 2 direito) — os mesmos números do protocolo; os laterais ficam de fora. */
export function mensagemBotao(botao: number, apertado: boolean, p: PontoNormalizado): string | null {
  if (botao !== 0 && botao !== 1 && botao !== 2) {
    return null;
  }
  return JSON.stringify({ t: 'b', b: botao, d: apertado, x: p.x, y: p.y });
}

/**
 * Roda do DOM → roda do Windows. No DOM, deltaY positivo é para baixo; no Windows, positivo é para cima
 * (120 = um "clique"). Na horizontal os dois usam positivo = direita. deltaMode: 0 pixels, 1 linhas, 2 páginas.
 */
export function mensagensRoda(deltaX: number, deltaY: number, deltaMode: number): string[] {
  const fator = deltaMode === 1 ? 40 : deltaMode === 2 ? 120 : 1.2; // ~100 px ou 3 linhas por clique
  const mensagens: string[] = [];
  const vertical = passoRoda(-deltaY * fator);
  if (vertical !== 0) {
    mensagens.push(JSON.stringify({ t: 'w', d: vertical, h: false }));
  }
  const horizontal = passoRoda(deltaX * fator);
  if (horizontal !== 0) {
    mensagens.push(JSON.stringify({ t: 'w', d: horizontal, h: true }));
  }
  return mensagens;
}

function passoRoda(v: number): number {
  const inteiro = Math.round(v);
  return Math.max(-RODA_MAXIMA, Math.min(RODA_MAXIMA, inteiro)) || 0; // || 0 evita -0
}

/** Tecla física (KeyboardEvent.code); o agente traduz para scancode e ignora as que não conhece. */
export function mensagemTecla(codigo: string, apertada: boolean): string | null {
  return codigo ? JSON.stringify({ t: 'k', c: codigo, d: apertada }) : null;
}

/** Solta tudo o que estiver apertado (o vídeo perdeu o foco, a aba saiu de cena...). */
export const MENSAGEM_SOLTAR_TUDO = JSON.stringify({ t: 'r' });

/**
 * Ctrl+Alt+Del no computador. Não dá para mandar como teclas (o Windows reserva a sequência ao teclado físico): o
 * agente usa SendSAS, e só se a trava do acesso não assistido estiver liberada lá (ADR-018).
 */
export const MENSAGEM_CTRL_ALT_DEL = JSON.stringify({ t: 'cad' });
