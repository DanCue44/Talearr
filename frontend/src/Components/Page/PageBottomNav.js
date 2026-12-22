import classNames from 'classnames';
import React, { Component } from 'react';
import Icon from 'Components/Icon';
import Link from 'Components/Link/Link';
import { icons } from 'Helpers/Props';
import locationShape from 'Helpers/Props/Shapes/locationShape';
import translate from 'Utilities/String/translate';
import { getActiveParent, links } from './Sidebar/PageSidebar';
import styles from './PageBottomNav.css';

// The sections that get their own place in the pill; the rest sit under More.
const MAIN = ['/', '/wanted/missing', '/calendar', '/activity/queue'];

function getTitle(link) {
  return typeof link.title === 'function' ? link.title() : link.title;
}

// Talearr: on a phone the menu is a floating pill at the bottom, with a round Add button
// beside it.
class PageBottomNav extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    this.state = {
      isMoreOpen: false
    };
  }

  componentDidUpdate(prevProps) {
    if (prevProps.location.pathname !== this.props.location.pathname && this.state.isMoreOpen) {
      this.setState({ isMoreOpen: false });
    }
  }

  //
  // Listeners

  onMorePress = () => {
    this.setState({ isMoreOpen: !this.state.isMoreOpen });
  };

  //
  // Render

  render() {
    const { location } = this.props;
    const { isMoreOpen } = this.state;

    const urlBase = window.Chaptarr.urlBase;
    const pathname = urlBase ? location.pathname.substr(urlBase.length) || '/' : location.pathname;
    const activeParent = getActiveParent(pathname, links);
    const main = MAIN.map((to) => links.find((link) => link.to === to)).filter(Boolean);
    const more = links.filter((link) => !MAIN.includes(link.to) && !link.hideWhenSetUp);
    const isMoreCurrent = more.some((link) => link.to === activeParent);

    return (
      <div className={styles.bar}>
        {
          isMoreOpen ?
            <div className={styles.sheet}>
              {
                more.map((link) => {
                  return (
                    <Link
                      key={link.to}
                      className={styles.sheetLink}
                      to={link.to}
                    >
                      <Icon name={link.iconName} />
                      {getTitle(link)}
                    </Link>
                  );
                })
              }
            </div> :
            null
        }

        <nav
          className={styles.pill}
          aria-label="Main"
        >
          {
            main.map((link) => {
              const isCurrent = link.to === activeParent && !isMoreOpen;

              return (
                <Link
                  key={link.to}
                  className={classNames(styles.item, isCurrent && styles.isCurrent)}
                  to={link.to}
                  aria-current={isCurrent ? 'page' : undefined}
                >
                  <Icon
                    name={link.iconName}
                    size={20}
                  />
                  <span className={styles.label}>{getTitle(link)}</span>
                </Link>
              );
            })
          }

          <Link
            className={classNames(styles.item, (isMoreOpen || isMoreCurrent) && styles.isCurrent)}
            aria-expanded={isMoreOpen}
            onPress={this.onMorePress}
          >
            <Icon
              name={icons.NAVBAR_COLLAPSE}
              size={20}
            />
            <span className={styles.label}>{'More'}</span>
          </Link>
        </nav>

        <Link
          className={styles.add}
          to="/add/search"
          aria-label={translate('Add')}
        >
          <Icon
            name={icons.ADD}
            size={22}
          />
        </Link>
      </div>
    );
  }
}

PageBottomNav.propTypes = {
  location: locationShape.isRequired
};

export default PageBottomNav;
