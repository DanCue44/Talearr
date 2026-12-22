import React, { useState } from 'react';
import TextInput from 'Components/Form/TextInput';
import Link from 'Components/Link/Link';
import PageContent from 'Components/Page/PageContent';
import PageContentBody from 'Components/Page/PageContentBody';
import translate from 'Utilities/String/translate';
import SettingsToolbarConnector from './SettingsToolbarConnector';
import styles from './Settings.css';

function Settings() {
  const [search, setSearch] = useState('');
  const groups = [
    {
      heading: 'Files',
      links: [
        { to: '/settings/mediamanagement', name: translate('MediaManagement'), summary: translate('MediaManagementSettingsSummary') },
        { to: '/settings/conversion', name: translate('Conversion'), summary: translate('ConversionSettingsSummary') }
      ]
    },
    {
      heading: 'Quality',
      links: [
        { to: '/settings/profiles', name: translate('Profiles'), summary: translate('ProfilesSettingsSummary') },
        { to: '/settings/customformats', name: translate('CustomFormats'), summary: translate('CustomFormatsAndSettings') }
      ]
    },
    {
      heading: 'Finding books',
      links: [
        { to: '/settings/indexers', name: translate('Indexers'), summary: translate('IndexersSettingsSummary') },
        { to: '/settings/downloadclients', name: translate('DownloadClients'), summary: translate('DownloadClientsSettingsSummary') },
        { to: '/settings/importlists', name: translate('Lists'), summary: translate('ListsSettingsSummary') }
      ]
    },
    {
      heading: 'After import',
      links: [
        { to: '/settings/connect', name: translate('Connect'), summary: translate('ConnectSettingsSummary') },
        { to: '/settings/metadata', name: translate('Metadata'), summary: translate('MetadataSettingsSummary') }
      ]
    },
    {
      heading: 'Comics',
      links: [
        { to: '/settings/comics', name: 'Comics', summary: 'Comics and manga folders, age ratings and kids folders, and where ratings come from' }
      ]
    },
    {
      heading: 'Talearr',
      links: [
        { to: '/settings/tags', name: translate('Tags'), summary: translate('TagsSettingsSummary') },
        { to: '/settings/general', name: translate('General'), summary: translate('GeneralSettingsSummary') },
        { to: '/settings/ui', name: translate('Ui'), summary: translate('UISettingsSummary') },
        { to: '/system/quickstart', name: translate('Quickstart'), summary: translate('QuickstartSettingsSummary') }
      ]
    }
  ];
  const query = search.toLowerCase();
  const filteredGroups = groups.map((group) => ({
    ...group,
    links: group.links.filter((link) =>
      link.name.toLowerCase().includes(query) || link.summary.toLowerCase().includes(query)
    )
  })).filter((group) => group.links.length);

  return (
    <PageContent title={translate('Settings')}>
      <SettingsToolbarConnector
        hasPendingChanges={false}
      />

      <PageContentBody>
        <div className={styles.search}>
          <TextInput
            name="settingsSearch"
            placeholder="Find a setting"
            value={search}
            onChange={({ value }) => setSearch(value)}
          />
        </div>

        {filteredGroups.length ? (
          <div className={styles.groups}>
            {filteredGroups.map((group) => (
              <section key={group.heading}>
                <h2 className={styles.heading}>{group.heading}</h2>
                {group.links.map((link) => (
                  <Link
                    key={link.to}
                    className={styles.link}
                    to={link.to}
                  >
                    <div className={styles.name}>{link.name}</div>
                    <div className={styles.summary}>{link.summary}</div>
                  </Link>
                ))}
              </section>
            ))}
          </div>
        ) : 'No settings match.'}
      </PageContentBody>
    </PageContent>
  );
}

Settings.propTypes = {
};

export default Settings;
