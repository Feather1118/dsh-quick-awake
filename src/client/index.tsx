/** Browser half: the Settings section and a headless reporter for the active conversation. */
import type { Context } from '@deepseek-ai/cordis'
import { dictionaries, settingsLocaleNamespace } from './locales'
import { SettingsSection } from './SettingsSection'
import { ActiveSessionReporter } from './Reporter'
import { QuickAwakeTracker } from './tracker'

/** Core services used during activation; slot props arrive through the standard seat. */
export const inject = ['slots', 'connection', 'configForms', 'locale', 'uiWorkspace']

/** Host entry id / configForms namespace of the `quick-awake` row. */
const CONFIG_NAMESPACE = 'quick-awake'

export function apply(ctx: Context): void {
  ctx.effect(
    () => ctx.locale.register(settingsLocaleNamespace, dictionaries),
    'quick-awake: settings labels',
  )
  const translate = ctx.locale.bind(settingsLocaleNamespace)

  const tracker = new QuickAwakeTracker(ctx.connection, id => ctx.uiWorkspace.openSession(id))
  ctx.effect(() => () => tracker.dispose(), 'quick-awake: dispose active session reporter')

  ctx.effect(
    () => ctx.configForms.whileServed([CONFIG_NAMESPACE], () => {
      const scope = ctx.configForms.get(CONFIG_NAMESPACE)
      return ctx.slots.inject('settings.section', () =>
        ctx.slots.register(
          {
            name: 'settings.section',
            id: 'quick-awake',
            order: 46,
            label: () => translate('title'),
            locale: settingsLocaleNamespace,
            inject: () => ({ scope, connection: ctx.connection }),
          },
          SettingsSection,
        ),
      )
    }),
    'quick-awake: settings section',
  )

  // A conversation input overlay is only mounted while that session's input is
  // on screen. Reporting from here follows what the page shows, not the last
  // session that happened to receive a reply in the background.
  ctx.slots.inject('conversation.input.overlay', () =>
    ctx.slots.register(
      {
        name: 'conversation.input.overlay',
        id: 'quick-awake-reporter',
        order: 60,
        inject: () => ({ tracker }),
      },
      ActiveSessionReporter,
    ),
  )
}
