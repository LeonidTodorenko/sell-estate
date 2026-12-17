# W4-Fix2 — пакет повторного ревью

## Финансовая база

Total Assets = доступный кошелёк + текущая стоимость активных инвестиций + текущая стоимость долей в активных объявлениях + подтверждённые открытые резервы по RequestedAmount. Полученная аренда уже входит в кошелёк. Доли при выставлении удаляются из инвестиционной позиции и учитываются в объявлении один раз. Итог округляется до центов методом ToEven перед проверкой порогов.

## Исправления и потребители

| Потребитель | Источник и применение |
|---|---|
| total-assets, assets-summary | InvestmentReserveTotals.ReadAssetsAsync, статус и отображаемая комиссия |
| Club Info | RequireAsync, статус, ставки, новые реферальные права |
| ReferralsController | RequireAsync в Serializable до списания, ставка и срок нового приглашения |
| RentalPayoutService | RequireAsync в Serializable до выплат всем владельцам |
| ShareOfferSettlement | RequireAsync в Serializable до расчёта комиссии с прибыли |
| ShareOfferController Demo | RequireAsync по отдельному журналу Demo до списаний |
| PersonalFinanceReader | Общий расчёт внутри Repeatable Read, неполные данные помечаются |

Обычные резервы проверяются InvestmentReservationProof. Demo проверяется по собственному журналу и журналу действий. Новые заявки содержат идентификатор источника. Для старых записей требуется однозначное совпадение. Неподтверждённые данные не дают клубного статуса и блокируют финансовую операцию, требующую его.

Скидка принадлежит приглашённому по RefereeUserId и сохраняется после окончания срока награды. Награда пригласившему по InviterUserId выплачивается только до RewardValidUntil. Это соответствует разделу аренды в BUSINESS-RULES. Ставки, сроки и сохранённые условия не изменены.

## Независимые ожидаемые величины и результаты

| Сценарий | Ожидание и проверенный результат |
|---|---|
| A | 9800 + 100 + 200 = 10100, Expert, 9%, аренда 100 → 91, прибыль продажи 100 → комиссия 9, новое право 1% на год |
| B | Ниже, на уровне и выше 10k, 50k, 100k, 1m проверены статус, ставка и право награды. При 100k статус VIP сохраняется, право меняется при 1m |
| C | Pending, carried, частичное и полное принятие, отказ и возврат проверены. Изменение цены не меняет RequestedAmount |
| D | PostgreSQL 17.4, второй контекст фиксирует списание 200 и резерв между чтениями. Первый снимок 1000 + 100 + 0 = 1100, следующий 800 + 100 + 200 = 1100 |
| E | Demo покупатель 2000 → 900, продавец 1000 → 2090. Журнал 1100 продажи и покупки, 10 комиссии. Cash Flow и история показывают чистые 1090 |
| F | Отмена Demo удерживает 5, журнал содержит CancelListingFee 5 |
| G | Приглашённый платит 7% с прибыли 100 при действующей и истёкшей связи. Награда 0.35 только при действующей связи |
| H | Исторический fee=10,00 восстанавливается только в представлении. При возможной отдельной проводке повтор не добавляется, история помечается неполной |
| I–J | Неподтверждённый Demo резерв исключён, продажа с комиссией отклонена без изменения кошельков. Normal журнал не подтверждает Demo |
| K | Проверки доступности, включая RU/EN Assistant, разные Normal/Demo остатки и carried, входят в целевой набор |

Исторические записи и отчёты не менялись. Старая отмена восстанавливается по однозначному журналу действий; при неоднозначности история помечается неполной. Неоднозначные старые комиссии не восстанавливаются автоматически.

## Проверки

- Изолированная PostgreSQL 17.4, целевой набор с финансовыми, инвестиционными, рыночными, арендными и Assistant проверками — 225 успешно.
- Полный доступный Backend suite без подключения к выделенной PostgreSQL — 487 успешно, 71 пропущено.
- Backend Release — успешно.
- WebApp — 58 тестов, production build успешно.
- Android — 65 Jest тестов, Metro bundle успешно. TypeScript сохраняет 9 ошибок LoginScreen. Сравнение с 63dd593 подтвердило те же коды и сообщения сдвинутыми на одну строку. Пользовательские файлы не изменялись.

## Изменённые файлы

- RealEstateInvestment/Helpers/InvestmentReserveTotals.cs
- RealEstateInvestment/Helpers/InvestmentStages.cs
- RealEstateInvestment/Helpers/DemoWalletHistory.cs
- RealEstateInvestment/Controllers/InvestmentController.cs
- RealEstateInvestment/Controllers/UserController.cs
- RealEstateInvestment/Controllers/ShareOfferController.cs
- RealEstateInvestment/Controllers/ReferralsController.cs
- RealEstateInvestment/Controllers/PersonalCashFlowController.cs
- RealEstateInvestment/Services/RentalPayoutService.cs
- RealEstateInvestment/Services/ShareOfferSettlement.cs
- RealEstateInvestment/Services/Assistant/PersonalFinanceReader.cs
- RealEstateInvestment.Tests/FinancialReviewW4Tests.cs
- RealEstateInvestment.Tests/FinancialConsistencyFix2Tests.cs
- docs/W4-Fix2-review.md

Ограничения — исторические неподтверждённые записи требуют отдельной сверки. Схема, production, зависимости и Android toolchain не менялись. Push и deployment не выполнялись.
