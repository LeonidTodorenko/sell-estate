import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)(process.env.PLAYWRIGHT_MODULE || 'playwright');
const base = process.env.SMOKE_BASE_URL || 'http://127.0.0.1:4175';
const first = '11111111-1111-1111-1111-111111111111';
const second = '22222222-2222-2222-2222-222222222222';
const position = { propertyId: first, title: 'Marina Rental Residence', shares: 2, listedShares: 1, value: 1000, listedValue: 500 };
const period = { trades: 2, shares: 3, volume: 600 };
const emptyPeriod = { trades: 0, shares: 0, volume: 0 };
const market = { propertyId: first, title: position.title, activeListings: 2, listedShares: 5,
  minOfferPrice: 100, maxOfferPrice: 200, averageOfferPrice: 160,
  last30: period, last90: period, history: [{ date: '2026-11-27', price: 125 }, { date: '2026-12-01', price: 150 }] };
const empty = { ...market, propertyId: second, title: 'Downtown Residence', activeListings: 0, listedShares: 0,
  minOfferPrice: null, maxOfferPrice: null, averageOfferPrice: null, last30: emptyPeriod, last90: emptyPeriod, history: [] };
const browser = await chromium.launch({ channel: 'msedge', headless: true });
try {
  for (const demo of [false, true]) {
    const context = await browser.newContext({ locale: 'ru-RU', viewport: { width: demo ? 390 : 1440, height: 900 } });
    const page = await context.newPage();
    const errors = [];
    let failMarket = false;
    page.on('pageerror', e => errors.push(e.message));
    await context.addInitScript(({ demo }) => {
      const claims = btoa(JSON.stringify({ sub: 'fixture-investor', exp: 9999999999, isDemo: demo }));
      localStorage.setItem('ownersclub.web.session.v1', JSON.stringify({
        accessToken: 'header.' + claims + '.signature', refreshToken: 'fixture-refresh',
        user: { id: 'fixture-investor' }, isDemo: demo,
      }));
    }, { demo });
    await context.route('**/*', async route => {
      const url = new URL(route.request().url());
      if (url.origin === new URL(base).origin && !url.pathname.startsWith('/api/')) return route.continue();
      if (!url.pathname.startsWith('/api/')) return route.abort();
      assert.equal(route.request().method(), 'GET');
      const send = json => route.fulfill({ json });
      if (url.pathname === '/api/analytics/portfolio') return send({
        demo, propertyCount: 1, total: demo ? null : 1000, listedValue: 500, largest: demo ? null : position,
        largestPercent: demo ? null : 100, positions: [{ ...position, value: demo ? null : 1000 }],
      });
      if (url.pathname === '/api/analytics/marketplace') {
        if (failMarket) return route.fulfill({ status: 503, json: { message: 'Fixture unavailable' } });
        return send({ demo, activeListings: 2, listedShares: 5, items: [market, empty] });
      }
      if (url.pathname.includes('/total-assets')) return send({});
      return send([]);
    });
    await page.goto(base + '/investments');
    const portfolio = page.getByRole('region', { name: 'Portfolio analytics' });
    await portfolio.getByText('Total property capital', { exact: true }).waitFor();
    if (demo) await portfolio.getByText('Portfolio allocation unavailable.').waitFor();
    else {
      await portfolio.getByRole('heading', { name: 'Portfolio by property' }).waitFor();
      assert.match(await portfolio.innerText(), /\$1,000\.00/);
    }
    await page.goto(base + '/marketplace');
    const analytics = page.getByRole('region', { name: 'Marketplace analytics' });
    await analytics.getByText('Weighted average offer price / share').waitFor();
    assert.match(await analytics.innerText(), /\$160\.00/);
    await analytics.getByRole('heading', { name: 'Completed sale price per share' }).waitFor();
    await analytics.getByLabel('Property for analytics', { exact: true }).selectOption(second);
    await analytics.getByText('No completed sale price history in the last 90 days.').waitFor();
    assert.match(await analytics.innerText(), /Unavailable/);
    assert.match(await analytics.innerText(), /\$0\.00/);
    failMarket = true;
    await analytics.getByRole('button', { name: 'Refresh analytics' }).click();
    await analytics.getByRole('alert').waitFor();
    failMarket = false;
    await analytics.getByRole('button', { name: 'Try again' }).click();
    await analytics.getByText('No completed sale price history in the last 90 days.').waitFor();
    assert.deepEqual(errors, []);
    await context.close();
  }
  console.log('Portfolio and Marketplace analytics browser smoke passed for Normal and Demo, ru-RU, 1440px and 390px.');
} finally { await browser.close(); }
