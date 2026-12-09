import LocaleController from './LocaleController'
import Pharmacy from './Pharmacy'
import Settings from './Settings'

const Controllers = {
    LocaleController: Object.assign(LocaleController, LocaleController),
    Pharmacy: Object.assign(Pharmacy, Pharmacy),
    Settings: Object.assign(Settings, Settings),
}

export default Controllers