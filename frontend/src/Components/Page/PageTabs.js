import classNames from 'classnames';
import PropTypes from 'prop-types';
import React from 'react';
import Link from 'Components/Link/Link';
import locationShape from 'Helpers/Props/Shapes/locationShape';
import { getActiveParent, links } from './Sidebar/PageSidebar';
import styles from './PageTabs.css';

// Talearr: the pages of the current menu section, as a row of tabs above the page.
function getTitle(page) {
  return typeof page.title === 'function' ? page.title() : page.title;
}

function getPaths(page) {
  return page.pages ? page.pages.map((subPage) => subPage.to) : [page.to];
}

// Talearr: Settings has too many pages for a row, so on a wide screen they are a grouped
// list beside the page. Pages left out of a group land in the last one.
const SETTINGS_GROUPS = [
  ['Files', ['/settings/mediamanagement', '/settings/conversion']],
  ['Quality', ['/settings/profiles', '/settings/customformats']],
  ['Finding books', ['/settings/indexers', '/settings/downloadclients', '/settings/importlists']],
  ['After import', ['/settings/connect', '/settings/metadata']],
  ['Comics', ['/settings/comics']],
  ['Talearr', ['/settings/tags', '/settings/general', '/settings/ui']]
];

function getPathname(location) {
  const urlBase = window.Chaptarr.urlBase;

  return urlBase ? location.pathname.substr(urlBase.length) || '/' : location.pathname;
}

// True when the current page shows its section as a list beside it, not as a row above it.
export function usesSideList(location, isSmallScreen) {
  const pathname = getPathname(location);

  return !isSmallScreen && pathname.startsWith('/settings/');
}

function groupPages(pages) {
  const grouped = SETTINGS_GROUPS.map(([title, paths]) => {
    return {
      title,
      pages: paths.map((to) => pages.find((page) => page.to === to)).filter(Boolean)
    };
  });

  const placed = grouped.flatMap((group) => group.pages);
  const rest = pages.filter((page) => !placed.includes(page));

  grouped[grouped.length - 1].pages.push(...rest);

  return grouped.filter((group) => group.pages.length);
}

function PageTabs({ location, isSide }) {
  const pathname = getPathname(location);
  const section = links.find((link) => link.to === getActiveParent(pathname, links));
  const pages = (section && section.children) || [];

  // The longest match wins, so /settings/importlists is not taken for a shorter sibling.
  const current = pages
    .filter((page) => getPaths(page).some((to) => pathname.startsWith(to)))
    .sort((a, b) => b.to.length - a.to.length)[0];

  // A tab can hold a few pages of its own (Tidy up), listed in a second row.
  const subPages = (current && current.pages) || [];

  // Pages of the section that are not tabs themselves (Ignored Downloads, Migrate, the
  // Settings home page) keep the title and the row.
  const inSection = section && section.to !== '/' && (
    pathname.startsWith(section.to) ||
    (section.alias && pathname.startsWith(section.alias))
  );

  if (!current && !inSection) {
    return null;
  }

  const title = <h1 className={styles.title}>{getTitle(section)}</h1>;

  function renderPage(page, className, currentClassName) {
    const StatusComponent = page.statusComponent;
    const isCurrent = page === current;

    return (
      <Link
        key={page.to}
        className={classNames(className, isCurrent && currentClassName)}
        to={page.to}
        aria-current={isCurrent ? 'page' : undefined}
      >
        {getTitle(page)}

        {
          StatusComponent ?
            <span className={styles.status}>
              <StatusComponent />
            </span> :
            null
        }
      </Link>
    );
  }

  if (isSide) {
    return (
      <nav
        className={styles.side}
        aria-label={getTitle(section)}
      >
        {title}

        {
          groupPages(pages).map((group) => {
            return (
              <div
                key={group.title}
                className={styles.group}
              >
                <div className={styles.groupTitle}>{group.title}</div>
                {group.pages.map((page) => renderPage(page, styles.sideLink, styles.isCurrent))}
              </div>
            );
          })
        }
      </nav>
    );
  }

  return (
    <nav
      className={styles.tabs}
      aria-label={getTitle(section)}
    >
      {title}

      {
        // The Settings home page lists every page itself.
        pages.length > 1 && pathname !== '/settings' ?
          pages.map((page) => renderPage(page, styles.tab, styles.isCurrent)) :
          null
      }

      {
        subPages.length ?
          <div className={styles.subPages}>
            {
              subPages.map((subPage) => {
                const isCurrent = pathname.startsWith(subPage.to);

                return (
                  <Link
                    key={subPage.to}
                    className={classNames(styles.subPage, isCurrent && styles.isCurrentSubPage)}
                    to={subPage.to}
                    aria-current={isCurrent ? 'page' : undefined}
                  >
                    {getTitle(subPage)}
                  </Link>
                );
              })
            }
          </div> :
          null
      }
    </nav>
  );
}

PageTabs.propTypes = {
  location: locationShape.isRequired,
  isSide: PropTypes.bool
};

export default PageTabs;
