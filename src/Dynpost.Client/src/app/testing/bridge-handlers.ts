import { BridgeMessages, BridgeMessageType } from '../models/messages';

/** Fake answers to bridge messages, each handler typed by its message's payload. */
export type BridgeHandlers = {
  [T in BridgeMessageType]?: (payload: BridgeMessages[T]['payload']) => unknown;
};

/** Answers a message with its handler in `handlers`; a message without one fails the test. */
export function answer(handlers: BridgeHandlers, type: string, payload: unknown): unknown {
  const handler = handlers[type as BridgeMessageType] as
    ((payload: unknown) => unknown) | undefined;
  if (!handler) throw new Error(`Unexpected message ${type}`);
  return handler(payload);
}
