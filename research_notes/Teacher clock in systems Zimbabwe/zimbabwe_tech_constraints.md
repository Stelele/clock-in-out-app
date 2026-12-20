# Zimbabwe Technology & Infrastructure Constraints for an Online Teacher Clock-in/Clock-out System

**Scope note:** Research compiled December 2026. Statistics are from 2023–2026 unless stated. Two important measurement conflicts recur across sources and are flagged below: (1) "internet penetration" from regulator subscription counts (POTRAZ, 81.49% for 2024) versus survey-based individual internet use (DataReportal/Kepios and ITU, ~38–42%); (2) mobile data prices (Cable.co.uk vs POTRAZ). Design decisions should rely on the survey-based figures and on school-level access data, not subscription totals.

---

## 1. Internet penetration, connectivity and data-cost realities

### Takeaway
Zimbabwe is mobile-only for nearly all internet access, but individual internet use is only ~38–42%, and fast mobile coverage is heavily urban-skewed (4G reaches roughly a quarter to a third of rural people, versus ~95–96% of urban people). Fixed broadband is a small niche. Data is affordable only relative to very low incomes and is priced in a volatile local currency, so a teacher-facing clock-in web app must be data-light, work on 3G, and not assume permanent connectivity.

### Cited Findings
- 6.54 million internet users in October 2025 = 38.4% of the population; 10.5 million people (61.6%) offline — DataReportal/Kepios, *Digital 2026: Zimbabwe* (published late 2025): https://datareportal.com/reports/digital-2026-zimbabwe
- 6.45 million internet users in January 2025 = 38.4% penetration; 15.2 million cellular connections = 90.6% of population; GSMA Intelligence says 93.3% of mobile connections are "broadband" (3G/4G/5G), with the caveat this is not a proxy for mobile data use — DataReportal, *Digital 2025: Zimbabwe* (March 2025): https://datareportal.com/reports/digital-2025-zimbabwe
- An independent 2025 source citing 2024 figures puts internet use at 41.6%, and says 4G reaches 63.5% of rural Zimbabweans versus 96% of urban Zimbabweans — *The Herald*, "Zimbabwe's data tariffs are undermining STEM and economic development" (search result snippet): https://www.heraldonline.co.zw/zimbabwes-data-tariffs-are-undermining-stem-and-economic-development/
- POTRAZ 2024 Annual Sector Performance Report: 12,493,098 active internet/data subscriptions at 31 Dec 2024, up 11.14% from 11,240,969 in 2023; "internet penetration" rose from 73.3% to 81.49%. Of these, **12,170,615 (97.4%) are 3G/HSDPA/LTE mobile subscriptions**; fixed/other lines are: Fixed LTE 102,105; DSL 97,667; active fibre 79,416; VSAT 23,410; WiMAX 16,814; leased lines 2,871 — POTRAZ (2025): https://t3n9sm.c2.acecdn.net/wp-content/uploads/2025/04/POTRAZ-Annual-Sector-Report-2024.pdf
- Mobile data traffic was 299.77 petabytes in 2024, up 75.09% from 171.21 PB in 2023 — POTRAZ 2024 Annual Report: https://t3n9sm.c2.acecdn.net/wp-content/uploads/2025/04/POTRAZ-Annual-Sector-Report-2024.pdf
- Mobile subscriptions were 15,677,094 at end-2024 ("102.26% penetration"): Econet 11,332,804; NetOne 3,963,193; Telecel 381,097 — POTRAZ 2024 Annual Report: https://t3n9sm.c2.acecdn.net/wp-content/uploads/2025/04/POTRAZ-Annual-Sector-Report-2024.pdf
- Fixed telephone lines fell to 298,047 in 2024, fixed tele-density 1.94% — POTRAZ 2024 Annual Report: https://t3n9sm.c2.acecdn.net/wp-content/uploads/2025/04/POTRAZ-Annual-Sector-Report-2024.pdf
- POTRAZ data cited by Connecting Africa: 4G had 95.9% penetration in urban areas versus **29% in rural areas** — Connecting Africa, "Zimbabwe to remove import duty on mobile devices": https://connectingafrica.com/regulation/zimbabwe-to-remove-import-duty-on-mobile-devices
- Another citation of POTRAZ's 2024 annual report says 4G reached **95% of the urban population but only 24.6% of rural people**, up from 3.75% a year earlier — Voyafi country page citing POTRAZ: https://voyafi.app/esim/zw
- Econet's 3G network covers ~50% of Zimbabwe's geography and ~80% of the population; its 4G network reaches ~32% of geography and ~69% of population — MISA Zimbabwe, "Internet affordability and access in Zimbabwe" (Aug 2026, search result snippet): https://zimbabwe.misa.org/2026/08/16/internet-affordability-and-access-in-zimbabwe
- Starlink's 2024 entry drove a 361.46% jump in VSAT subscriptions to 23,410 (from 5,073), but satellite remains a tiny share of total connections — POTRAZ 2024 Annual Report: https://t3n9sm.c2.acecdn.net/wp-content/uploads/2025/04/POTRAZ-Annual-Sector-Report-2024.pdf
- Data-price dispute: Cable.co.uk (Sept 2023) ranked Zimbabwe the world's most expensive mobile data at an average **US$43.75 per GB**; POTRAZ disputed this and stated the average was **US$3.21 per GB** — Freedom House, *Freedom on the Net 2024 – Zimbabwe*: https://freedomhouse.org/country/zimbabwe/freedom-net/2024
- After Econet raised data prices 100% in October 2023, 1GB averaged **US$3.54** (NetOne raised prices similarly); neighbouring benchmarks cited were South Africa US$1.81, Eswatini US$1.26, Mozambique US$0.78, Malawi US$0.38 per GB — Business Day, "Zimbabwe's internet costs surge" (Jan 2024): https://www.businessday.co.za/bd/world/africa/2024-01-10-zimbabwes-internet-costs-surge-putting-small-firms-out-of-business/
- Operators' association TOAZ: mobile operator **ARPU is under US$5 per month**; the regulated maximum local-currency data tariff was ZWL$29.87/MB, about US$0.35 per MB at then-current rates — The Herald via TOAZ, "Data consumed on mobile networks increases five-fold" (April 2024): https://www.heraldonline.co.zw/data-consumed-on-mobile-networks-increases-five-fold/
- Econet's October 2024 ZiG tariffs after currency devaluation: **ZiG 0.166 per MB for data** (a 1GB bundle ≈ ZiG 170.11), voice ZiG 0.0177/sec, **SMS ZiG 0.2161 per message**; monthly bundles included 1.4GB for ZiG 137.70 and a 5GB private-Wi-Fi monthly bundle for ZiG 373.32; platform-specific bundles for WhatsApp/Facebook existed alongside general bundles — Paynow Blog (Oct 2024): https://paynow.co.zw/blog/econets-october-2024-zig-price-adjustments/ and Telecompaper: https://www.telecompaper.com/news/econet-zimbabwe-hikes-prices-for-calls-sms-and-data-services--1516804
- Tariffs are repeatedly revised (POTRAZ approved three upward internet-tariff reviews in 2023; Econet raised prices again in Oct 2024 after a 43% ZiG devaluation) — Freedom House FOTN 2024: https://freedomhouse.org/country/zimbabwe/freedom-net/2024 and SAMENA Daily News (Oct 2024): https://www.samenacouncil.org/samena_daily_news?news=102727
- Affordability: 1GB of prepaid mobile data cost 4.26% of monthly GNI per capita, and fixed broadband 10.04%, per the 2022 Inclusive Internet Index cited by Freedom House (2024) — https://freedomhouse.org/country/zimbabwe/freedom-net/2024
- Mobile internet/data services were 43.9% of mobile operator revenue in 2024 (up from 38.3% in 2023), showing data is the main growth product and operators are financially stretched (cost-to-income ratio rose from 40.88% to 51.02%) — POTRAZ 2024 Annual Report: https://t3n9sm.c2.acecdn.net/wp-content/uploads/2025/04/POTRAZ-Annual-Sector-Report-2024.pdf

### Inferences
- The working target device is a mobile phone on 3G/4G, not a desktop; a clock-in app must be mobile-browser-first.
- Individual online reach among teachers will be higher than the national 38% (employed, urban-weighted, smartphone studies show WhatsApp fluency), but still far from universal; rural teachers are the hardest-to-reach segment.
- Coverage figures conflict because some measure land area, some population, and some "penetration" of subscriptions; assume that a meaningful minority of rural schools have no usable 4G and many have only patchy 2G/3G.
- At ARPU < US$5/month and data costs in the US$2–5/GB range (POTRAZ/operator figures, disputed), a few-hundred-KB page load is a material recurring cost for a teacher; per-clock-in payload must be in the low tens of KB, or transmitted over SMS/USSD.
- Data prices can jump sharply with currency moves, so price-sensitive design and institutional (school/donor/ministry) funding of data are safer than assuming teacher-paid data.

### Gaps
- No reliable 2025–2026 measurement of monthly data spend specifically by teachers.
- Rural 4G coverage figures conflict (24.6%, 29%, 63.5%) across POTRAZ citations; likely different metrics/metric years, not resolved here.
- No source found on the proportion of Zimbabwean schools with functioning 3G/4G signal at the school compound (as opposed to connected status — see §2).
- Starlink retail pricing and whether its coverage meaningfully serves rural schools was not found.
- No 2025 or 2026 POTRAZ data cost per GB is quoted; latest explicit per-GB figures are 2023–2024.

---

## 2. Electricity: load shedding, school power, and implications for an always-online system

### Takeaway
Zimbabwe's 2024 power crisis was severe (282 load-shedding days, ~14 h/day average; >18 h in some areas) and schools were directly affected: only ~74–79% of schools have grid electricity, power is often available only at night, and UNICEF's own programme concluded solar is the most reliable school solution. 2025 showed a dramatic improvement, with ZESA claiming ~346 days without load shedding, but reports at the end of 2025 still described prolonged blackouts, so the system cannot assume uninterrupted power.

### Cited Findings
- ZETDC 2024 Annual Report: load shedding occurred on **282 days in 2024** (vs 266 in 2023), with **average duration rising from 10.48 to 14 hours/day**; total energy load-shed rose from 1,335.34 GWh to 1,618.62 GWh; peak demand supplied was 1,841 MW against a 2,564 MW target; system losses 18.55% — ZETDC Annual Report 2024 (via MIF): https://mif.co.zw/wp-content/uploads/2026/08/2024-ZETD-Annual-Report.pdf
- Causes in 2024: low water at Kariba (Kariba South generating 185 MW vs 1,050 MW installed; dam 3% full in Jan 2025) and breakdowns at Hwange; coal supplied ~42% of electricity, hydro ~35%, IPPs ~3%, imports ~20% — Engineering News / Thomson Reuters Foundation (Jan 2025): https://www.engineeringnews.co.za/article/dry-zimbabwe-hit-by-blackouts-but-renewables-still-underfunded-2025-01-28
- Nov 2024: up to 16 hours daily load shedding nationally; Harare residents up to 20 hours and some suburbs over three days without power — My Zimbabwe News (Nov 2024): https://www.myzimbabwe.co.zw/news/177070-zesa-speaks-on-16-hour-daily-loadshedding-zimbabwe-is-experiencing-situation-to-get-worse-over-us430-million-hwange-unit-7-and-8-debt.html
- Tertiary students reported power cuts of 14–20 hours/day, with some colleges and off-campus areas losing power for 24+ hours — University World News (Nov 2024): https://www.universityworldnews.com/post.php?story=20241110153949412
- EMIS 2024 (cited by UNICEF): only **32% of schools are connected to the internet**; pupil-to-computer ratio is 1:68 in primary and 1:27 in secondary schools; **74.3% of primary and 78.9% of secondary schools have grid electricity**, but supply is often unreliable and "frequently only available at night"; UNICEF says solar is the most reliable solution — UNICEF Zimbabwe education programme document (2024): https://www.unicef.org/zimbabwe/media/13116/file/Education_final.pdf
- UNICEF installed solar power in **154 rural schools**, supplied offline Learning Passport content, and procured laptops/tablets/projectors — same UNICEF document: https://www.unicef.org/zimbabwe/media/13116/file/Education_final.pdf
- MoPSE Permanent Secretary (July 2024): "Seventy percent of our schools are in rural areas where we do not have power or internet connectivity" — UNICEF Zimbabwe story (Oct 2024): https://www.unicef.org/zimbabwe/stories/zimbabwe-students-champion-digital-learning-pioneering-workshop
- MoPSE status (June 2024): 3,425 schools connected to the internet; 1,850 equipped with free Wi-Fi; **1,675 schools equipped with alternative energy (solar systems)**; 2,100 schools with computer labs; planned +2,000 connected schools (1,200 rural/800 urban), +750 labs — The Sunday Mail via Zimbabwe Situation (June 2024): https://www.zimbabwesituation.com/news/govt-connects-over-3-400-schools-to-internet/
- Government programme distributed 20 laptops, 2 printers and 2 interactive whiteboards to each of two Gweru schools, with 57 computer labs established nationally since the start of 2024; "Computer Lab per School Programme" — The Herald (May 2024): https://www.heraldonline.co.zw/gweru-schools-receive-ict-equipment/
- UNICEF handed over 815 laptops, 708 projectors and 2,112 tablets for 113 schools across seven districts in Manicaland, Matabeleland South and Masvingo (Jan 2026); a separate report notes government digital-learning support reached fewer than 5% of rural schools — UNICEF press release: https://www.unicef.org/zimbabwe/press-releases/unicef-hands-over-ict-devices-strengthen-digital-learning-zimbabwe ; Global Partnership for Education: https://globalpartnership.org/blog/zimbabwe-strengthening-digital-learning-underserved-schools ; Zimbabwe Now: https://zimbabwenow.co.zw/articles/govts-digital-learning-push-reaches-fewer-than-5-of-rural-schools
- 2025 improvement: ZESA cited **346 consecutive days without load shedding** by late 2025, alongside a smart-meter rollout — The Granite (2025): https://thegranite.co.zw/articles/zesa-says-zimbabwe-has-gone-346-days-without-load-shedding-as-smart-meter-rollout-advances ; Channel Africa: "Zimbabwe goes full year without daily power cuts": https://channelafrica.co.za/channelafrica/news/zimbabwe-goes-full-year-without-daily-power-cuts
- Conflicting Dec 2025 report: "ZESA promises festive power relief as Zimbabweans continue to endure up to 18-hour blackouts" — The Observer Zimbabwe (Dec 2025): https://theobserverzim.co.zw/2025/12/19/uninterrupted-electricity-for-christmas-blackouts-year-round-zesa-promises-festive-power-relief-as-zimbabweans-continue-to-endure-up-to-18-hour-blackouts
- ZESA says it is rolling out smart meters starting with high-risk urban areas, then rural business centres, schools and clinics — ZESA Megawatt Bulletin, Jul–Sep 2025: https://www.zesaholdings.co.zw/uploads/c6750223-a2eb-4dc2-bdff-54af9abf49e2.pdf

### Inferences
- An "always-online" design is not viable as the only mode: the server cannot assume a device is reachable at the moment of clock-in, and the teacher's phone may be uncharged or offline for hours/days.
- Offline capture with durable local storage and later sync is mandatory. Clock-in events should carry a client-generated timestamp and be validated server-side (device clocks can be wrong; hours logged offline must be reconcilable and auditable).
- Because 20–30% of schools lack grid power and many others lose it for 10–18 h/day, school-side kiosks, biometric terminals or desktop labs are unreliable endpoints; the teacher's personal phone (charged at home or via solar) is the realistic terminal.
- Solar-powered schools and solar/laptop donations are expanding but at very small coverage relative to ~10,000+ schools; do not assume school ICT infrastructure exists.
- 2025 improvement is real but not a guarantee; seasonal drought and Hwange breakdowns remain recurring risks. Design for graceful degradation and bursty upload when power returns (e.g., queue-and-drain).

### Gaps
- No national, up-to-date school-level downtime statistics for 2025–2026 (load-shedding hours specifically affecting schools).
- It is unclear how much of the 2025 "no load shedding" claim reflects suppressed urban demand, new generation, or favourable hydrology; independent verification not found.
- No data found on the share of teachers with personal solar/charging access or power banks.
- No data on how many schools run generators vs solar, or generator fuel affordability.

---

## 3. What devices teachers actually use: smartphones, feature phones and computers

### Takeaway
Roughly half of Zimbabwean adults own a smartphone, but **30% still rely on a basic phone** and ~18% have no phone at all (Findex 2024). Teachers are more digitally fluent than the average adult — WhatsApp, Word, Excel and PowerPoint are commonly used — but school-owned computers are scarce and shared. A teacher clock-in system should target smartphone browsers first and treat basic-phone users (likely a material share of rural teachers) as a supported fallback via USSD or SMS.

### Cited Findings
- World Bank Global Findex 2024 (Zimbabwe, adults 15+): **smartphone ownership 49.70%** (women 49.60%, men 49.81%); **basic phone 30.44%** (women 31.11%, men 29.67%); feature phone 1.49%; no phone 18.37% — World Bank Global Findex via Digital Finance: https://digitalfinance.worldbank.org/download/countrydata/203 ; corroborated at https://nationsinquiry.com/datasets/smartphone-ownership/2024
- A 2024 study of Zimbabwean secondary schools found teachers and learners "proficient in using applications such as WhatsApp, MS Word, Excel, and PowerPoint" — Dabengwa et al., *Cogent Education* (2024): https://www.tandfonline.com/doi/full/10.1080/2331186X.2024.2387911
- A 2025 study of Masvingo primary schools found **WhatsApp was the most-used platform in teaching and learning**, attributed to the affordability of WhatsApp bundles — *Frontiers in Education* (2025): https://www.frontiersin.org/journals/education/articles/10.3389/feduc.2025.1591857/pdf
- School computer access is very limited: 1:68 pupil-to-computer in primary and 1:27 in secondary schools; only 2,100 schools have computer labs (MoPSE, June 2024) — UNICEF: https://www.unicef.org/zimbabwe/media/13116/file/Education_final.pdf ; https://www.zimbabwesituation.com/news/govt-connects-over-3-400-schools-to-internet/
- In a 10-school Harare "Digital School" pilot, each school received 20 PCs, one teacher laptop, a projector, speakers, a printer and an offline content "Connect Device" — Computer Aid International case study (2024): https://www.computeraid.org/case-study/zimbabwe-digital-schools-providing-schools-with-ict-access-usage-and-skills/
- Government's per-school lab package is 20 laptops plus two printers and two interactive whiteboards per school (Gweru, 2024) — The Herald: https://www.heraldonline.co.zw/gweru-schools-receive-ict-equipment/
- Teachers' main personal device is therefore the mobile phone; WhatsApp is the de facto digital channel for teachers — see above sources.

### Inferences
- The addressable first-release user is the ~50% of adults (likely ~60–85% of working teachers, inference) with a smartphone and some data access; the remaining teachers — especially rural, older, or lower-income staff — need a basic-phone path or assistance from a school administrator.
- A native Android app is hard to justify for initial rollout (storage, updates, Play Store friction, low-end/RAM constraints); a mobile PWA plus USSD/SMS fallback has broader reach and no install cost.
- Since computer labs are shared teaching spaces, not teacher workstations, do not assume teachers can clock in on a school PC.
- Both mobile money (USSD) and teaching practice (WhatsApp) have already trained teachers to interact with text-menu interfaces and chat apps; these are familiar UX patterns.

### Gaps
- No national survey specifically measuring teachers' own device ownership (smartphone vs basic) or device models/specs.
- No data found on typical low-end Android specs (RAM/storage/screen) used in Zimbabwe in 2024–2026; should be measured in a pilot.
- No data on how many teachers have active mobile data plans vs only WhatsApp/social bundles.
- No exact figure for smartphone penetration from POTRAZ for 2024 (Findex is the best available adult-level measure).

---

## 4. Mobile money and payments: EcoCash, OneMoney and implications for a paid service

### Takeaway
Mobile money is the dominant payment rail: ~43% of adults have a mobile-money account (and roughly nine in ten account holders use mobile money), led by EcoCash with ~9 million registered users; USSD is the normal way to pay, including on basic phones. But with operator ARPU under US$5/month, teachers cannot bear significant per-seat subscription fees; payment should be low-cost (Paynow-style mobile-money checkout), institution/donor-funded, or tied to school budgets, and USSD-based payment flow should not be built in-house.

### Cited Findings
- Findex 2024: account ownership in Zimbabwe **49.5%** of adults; **mobile money account ownership 43.3%** (down 7.3 pp from 2021) — MFI Data Zimbabwe brief (Findex 2024): https://mfidata.com/countries/zimbabwe/brief.pdf
- Roughly nine in ten Zimbabwean adults with any account use mobile money (43.3% mobile money of 49.5% account ownership) — FinStatGlobe, "The Mobile Money Transaction Ecosystem": https://data.finstatglobe.com/articles/the-mobile-money-transaction-ecosystem
- EcoCash says it has **9 million registered customers**, reaching "over 90% penetration of the adult population" (company figure); EcoCash mobile money transaction volumes grew 21% and values 210% in the period reported — Econet Wireless Integrated Annual Report 2025 (FY ended Feb 2025): https://ewzinvestor.com/wp-content/uploads/2026/07/zw-eco-2025-ar-00.pdf
- Econet's mobile-money business reported a **55% increase in active subscribers and 79% growth in wallet funding** in Q3 2024 (quarter ended 30 Nov 2024) — The Herald (Jan 2025): https://www.heraldonline.co.zw/econet-wireless-zimbabwe-reports-strong-growth-in-mobile-money-and-insurance-sectors/
- Paynow, the local payment gateway, supports **EcoCash, OneMoney, InnBucks, Zimswitch, Omari, Visa and Mastercard** — Next Foundry, "Building SaaS that actually gets paid in Africa": https://nextfoundry.tech/blog/building-saas-that-gets-paid-in-africa
- USSD is the access channel for Econet's services, including bundles: Econet's YoMix is explicitly available "via USSD — for customers with feature phones that do not have internet access" — Econet Integrated Annual Report 2024: https://ewzinvestor.com/wp-content/uploads/2026/07/zw-eco-2024-ar-00.pdf
- USSD short codes are mainstream in Zimbabwe (mobile money, banking, bundles); *151# is cited as a common USSD menu example — IBZIM, "How to register a Netone or Econet USSD short code" (updated Sep 2026): https://ibzim.com/blog/how-to-register-econet-or-netone-business-shortcode
- Local school-management vendors already use mobile channels for parents: Clek advertises parent inspection of balances via USSD codes with no smartphone required; Rongeka sends absence notifications via SMS or WhatsApp; Edupro sends SMS to basic phones across Econet, NetOne and Telecel — Clek: https://clek.co.zw/school-management-software ; Rongeka/Ark Portal: https://arkportal.co.zw/blog/primary-school-management-software-zimbabwe ; Edupro: https://edupro.co.zw/modules/com-400.php
- Operator ARPU is under US$5/month — TOAZ via The Herald (April 2024): https://www.heraldonline.co.zw/data-consumed-on-mobile-networks-increases-five-fold/
- Consumer SMS price (Econet, Oct 2024): ZiG 0.2161 per SMS — Paynow Blog: https://paynow.co.zw/blog/econets-october-2024-zig-price-adjustments/ ; bulk A2P SMS via an aggregator was quoted at ZiG 7.29–8.25 per SMS (2026, eSMS Africa): https://esmsafrica.io/sms-api/zimbabwe (see §5)

### Inferences
- Any paid teacher subscription must be priced at a small fraction of US$5/month, or charged per school/term to the institution; per-teacher monthly billing is unlikely to be sustainable.
- Integrate a hosted gateway (e.g., Paynow) rather than building EcoCash/OneMoney direct integrations; this gives EcoCash, OneMoney, InnBucks, bank and card rails through one API.
- Because mobile money lives on USSD and basic phones, payment is available to feature-phone users even when the clock-in app itself is not; an SMS/USSD payment prompt is a plausible flow, but the merchant integration is still needed.
- SMS notifications cost money at scale (consumer SMS ~ZiG0.22; bulk A2P quoted much higher), so SMS should be used selectively (e.g., fallback clock-in confirmations, absence alerts) rather than for every event or routine notifications; data-based channels (WhatsApp/PWA push) should carry the rest.

### Gaps
- No public data on teacher willingness to pay for a clock-in app, or typical school budgets for software.
- No source verifies the exact per-transaction fees Paynow charges for EcoCash/OneMoney or school-payment pricing.
- OneMoney's market share and active-user numbers were not found; EcoCash dominates the available reporting.
- No data on the share of teachers who use mobile money themselves (adult-level 43.3% is the best proxy; teachers likely higher).
- The eSMS Africa ZiG per-SMS quote appears much higher than the consumer SMS tariff; it likely includes sender-ID/bulk A2P margins. Its exact USD equivalence at 2026 exchange rates was not verified.

---

## 5. Platform/stack constraints: hosting, data protection, SMS/USSD gateways and fallback viability

### Takeaway
There is no evidence of a local hosting mandate, but the Cyber and Data Protection Act makes POTRAZ the data-protection regulator and requires data-controller licensing plus notification for cross-border transfers. USSD and SMS fallbacks are viable and widely used in Zimbabwe, but USSD requires a separate commercial agreement/short code with each mobile operator (with POTRAZ numbering fees), so it is a business-development task, not just an API call. SMS gateways with direct local routes are readily available via several vendors.

### Cited Findings
- Zimbabwe's Cyber and Data Protection Act (2021) makes POTRAZ the data protection authority; data controllers must be licensed/registered with POTRAZ (Form DP1 under SI 155), with licence tiers based on the number of data subjects; processing data on 50+ people requires a data controller licence and a Data Protection Officer — Tremhost: https://tremhost.com/help/data-protection-act-website ; Lekkahub, "Hosting Personal Data on AWS Under Zimbabwe's CDPA": https://lekkahub.com/insights/cdpa-cloud-hosting-zimbabwe ; Sterling GRC: https://sterling-grc.com/standards/zimbabwe-data-protection-law
- Cross-border transfers: data controllers must notify POTRAZ of intent to transfer personal data outside Zimbabwe and meet conditions in POTRAZ's Cross-Border Transfer Guideline — POTRAZ guideline (published 2026): https://potraz.gov.zw/wp-content/uploads/2026/03/Guideline-on-cross-border-transfer-final.pdf ; Lekkahub summary (above)
- POTRAZ numbering fees (excl. VAT): **USSD System Access short code US$50 per annum; Premium Rated short code US$1,200 per annum** — POTRAZ "Numbering" page: https://potraz.gov.zw/?page_id=497
- Short-code procurement: businesses must apply separately to Econet and NetOne with a service proposal and expected traffic, get approval, integrate with the operator's gateway, and pass testing before going live; some short codes require POTRAZ approval; both operators charge acquisition and usage fees that depend on traffic and service type (no public price list or lead time given) — IBZIM (updated Sep 2026): https://ibzim.com/blog/how-to-register-econet-or-netone-business-shortcode
- SMS gateways serving Zimbabwe: SMSPoP connects directly to NetOne over SMPP and to Econet via the operator's own interface and exposes a REST API; InboxIQ offers a REST bulk-SMS/OTP API to Econet, NetOne and Telecel with delivery status; eSMS Africa offers REST and SMPP 3.4 direct routes to Econet, NetOne and Telecel, sender IDs, delivery webhooks, free sandbox, no setup fee, from US$20 pay-as-you-go, priced from ZiG 7.2875–8.25/SMS, plus two-way SMS short codes and voice IVR — SMSPoP: https://smspop.co.zw/sms-api-zimbabwe ; InboxIQ: https://inboxiq.co.zw/sms-api ; eSMS Africa: https://esmsafrica.io/sms-api/zimbabwe
- USSD is embedded in daily life (EcoCash, banking, bundles: *151# is a familiar short code) and Econet explicitly serves feature-phone users through USSD — Econet AR 2024: https://ewzinvestor.com/wp-content/uploads/2026/07/zw-eco-2024-ar-00.pdf ; IBZIM: https://ibzim.com/blog/how-to-register-econet-or-netone-business-shortcode
- Local school-software vendors treat SMS/USSD as standard: Clek offers USSD balance checks for parents without smartphones; Edupro states SMS reaches "any mobile number including basic feature phones"; Rongeka offers SMS/WhatsApp absence alerts — https://clek.co.zw/school-management-software ; https://edupro.co.zw/modules/com-400.php ; https://arkportal.co.zw/blog/primary-school-management-software-zimbabwe

### Inferences
- Hosting can be on offshore public cloud (AWS/GCP/Azure or cheaper equivalents) provided the project registers as a data controller with POTRAZ, appoints a DPO, and files the cross-border transfer notification; budget for annual licence renewal and DPO overhead. Local hosting is not required by any source found, but the compliance overhead is non-trivial for a small project.
- USSD fallback is viable for scale only if the app is prepared to negotiate with Econet and NetOne (and Telecel) separately and run short codes on multiple networks — slow, costly and operationally heavy; a single-network USSD MVP would exclude two-thirds of teachers (Econet has ~72% mobile market share; NetOne ~25%).
- SMS fallback has low technical barrier (multiple REST/SMPP vendors, one API), but high per-message cost at volume; use it for confirmations/OTP/exceptions rather than primary interaction.
- Because USSD sessions are real-time and session-based, a clock-in flow over USSD must complete within a single session; combine with SMS confirmations if the session times out.
- The CDPA makes storing teacher identity, phone numbers, location, and time records a regulated personal-data activity; collect and retain the minimum, and define retention.

### Gaps
- No public USSD session prices, revenue-share terms, or realistic onboarding lead times from Econet/NetOne/Telecel.
- No evidence found of a single cross-network USSD aggregator in Zimbabwe equivalent to Africa's Talking; whether one exists was not verified.
- The exact POTRAZ cross-border transfer approval process/timeline (notification vs approval) was not fully verified from the primary guideline text (secondary summaries conflict slightly).
- No data on enforcement intensity of CDPA registration for small edtech providers/startups.
- Whether POTRAZ registration/licensing fees are affordable for a small NGO/startup was not found.
- No sources found on local hosting norms for sensitive teacher/school data.

---

## 6. Common design patterns for digital services under these constraints

### Takeaway
The evidence points to an offline-first progressive web app for smartphones, backed by SMS/USSD fallbacks for basic-phone users and parents, with data-light UX (WhatsApp-bundle-level frugality), aggressive local persistence and sync, and institution-side payment via mobile money. Local and regional projects already use these patterns; a clock-in product should adopt them from day one rather than bolt on offline mode later.

### Cited Findings
- Offline-first PWA for low-resource settings is a proven pattern: THINKMD built an offline-first progressive web app that "could function with or without a network connection" for frontline workers whose mobile data allowances "can be as low as 20 MB per month" — Heroku customer case study: https://heroku.com/customers/thinkmd ; Salesforce: https://salesforce.com/blog/heroku-easy-app-creation-thinkmd
- Regional offline-first designs pair PWAs with local/sync databases: "Angular Progressive Web Apps with CouchDB and PostgreSQL lets mobile and KaiOS supply-chain tools keep working smoothly offline and synchronize cleanly once signal returns" — Mstadi, "Designing Offline-First Health Tech for Low-Resource Settings": https://mstadi.com/blog/offline-first-health-tech-across-africa
- CAMFED's platform for learners combined Android compatibility with offline-first content access, fast load times and asynchronous data transactions — 6B Systems case study: https://6b.systems/casestudy/camfed
- Education-specific offline pattern: UNICEF's Learning Passport was deployed in an offline version in Zimbabwe alongside solar power in 154 rural schools — UNICEF Zimbabwe (2024): https://www.unicef.org/zimbabwe/media/13116/file/Education_final.pdf
- USSD/SMS fallback for basic phones is used commercially in Zimbabwe: SMS to "any mobile number including basic feature phones", USSD balance/menu access, and WhatsApp/SMS notifications are standard features of local school-management products — Edupro: https://edupro.co.zw/modules/com-400.php ; Clek: https://clek.co.zw/school-management-software ; Rongeka: https://arkportal.co.zw/blog/school-attendance-tracking-software-zimbabwe
- WhatsApp is the dominant teacher communication tool and the cheapest data channel for many teachers, partly because operators sell platform-specific WhatsApp bundles — Frontiers in Education (2025): https://www.frontiersin.org/journals/education/articles/10.3389/feduc.2025.1591857/pdf ; Paynow Blog (Oct 2024, Econet platform-specific bundles): https://paynow.co.zw/blog/econets-october-2024-zig-price-adjustments/
- Offline-first/low-bandwidth design patterns are explicitly recommended for African low-resource settings in health tech, including sync when signal returns and asynchronous transactions — Mstadi (above); AfriPharm: https://afripharmhealth.com/offline.html
- Mobile money/bundle purchases themselves run on USSD, so users are accustomed to session-based menus and SMS confirmations — Econet AR 2024: https://ewzinvestor.com/wp-content/uploads/2026/07/zw-eco-2024-ar-00.pdf ; Paynow Blog: https://paynow.co.zw/blog/econets-october-2024-zig-price-adjustments/
- Local school-attendance products are already built around SMS/WhatsApp parent alerts triggered by teacher attendance entry, showing the operational pattern is accepted in Zimbabwean schools — Rongeka/Ark Portal: https://arkportal.co.zw/blog/school-attendance-tracking-software-zimbabwe ; Edupro: https://edupro.co.zw/modules/com-400.php

### Inferences (design implications for a clock-in app)
- **Core architecture:** offline-first PWA (service worker app-shell cache + IndexedDB event queue), small JS payload, no heavy framework/media, HTTP caching/CDN, works over 2G/3G and on low-RAM Android browsers.
- **Clock-in event model:** each punch is an immutable client-generated event {teacher ID, type, client timestamp, offline/online flag, device ID, optional geolocation}; synced idempotently with server-side receipt time; conflicts resolved by policy and flagged for school-admin review. This lets the system accept punches made during power/network outages and audit gaps later.
- **Auth offline:** cached credential (hashed PIN/biometric where supported) with local session; re-auth when online; avoid SMS OTP for every punch (especially offline).
- **Fallbacks:** (1) USSD menu on each MNO short code for basic-phone teachers and school admins (session-complete clock-in, SMS confirmation); (2) SMS two-way for exceptions, no-shows or confirmations; (3) school-admin web console that can bulk-record off-grid staff; (4) printable/exportable paper timesheet as last resort.
- **Data-light budget:** pre-cache app shell and teacher roster; sync only deltas; compress payloads; target <50 KB per session and no images by default; support WhatsApp-based notifications via click-to-chat or WhatsApp Business rather than SMS for non-urgent messages.
- **Power resilience:** never require device to be continuously online; queue syncs; resume uploads; avoid wake-lock/background processes that drain battery; tolerate days of offline operation (e.g., sync window of 7–30 days); server-side deduplication on retry.
- **Payments:** use a hosted mobile-money checkout (EcoCash/OneMoney via Paynow-like gateway) with SMS/USSD prompts; price per school/term, not high per-teacher fees; provide school-issued offline voucher codes as fallback.
- **Procurement/compliance:** register as data controller with POTRAZ, appoint DPO, file cross-border transfer notice before hosting teacher personal data offshore; minimize location tracking; publish a retention policy.
- **Pilot design:** start with smartphone/PWA in a small set of schools with mixed urban/rural and power conditions, measure actual device mix, data used per teacher per month, sync-failure rates, outage duration, and USSD/SMS costs; use those measurements to set the fallback thresholds.

### Gaps
- No Zimbabwe-specific published case study of a teacher attendance/clock-in system's offline sync performance, data usage or failure rates was found.
- No data on typical Android browser versions, RAM or storage of Zimbabwean teachers' phones.
- No evidence on the cost/feasibility of WhatsApp Business API in Zimbabwe or whether WhatsApp bundle zero-rating would extend to a third-party web app.
- No data on how schools currently record teacher attendance (paper registers vs biometrics vs WhatsApp) or how supervisors verify it.
- No local source quantifies the battery/charging behavior of teachers or time spent without a charged phone.
- No benchmark for acceptable sync latency in school payroll/HR contexts (e.g., whether hours/days offline are acceptable to the ministry or auditors).

---

### Cross-cutting source-conflict and reliability notes
- **Internet penetration:** POTRAZ's 81.49% (2024) is subscription-based and mobile-data subscriptions include inactive/multiple SIMs; DataReportal's 38.4% (2025) is individuals. Use the latter for user reach, but recognize teachers are likely above the national average.
- **Rural 4G:** figures of 24.6%, 29%, and 63.5% appear in different secondary citations of POTRAZ; likely reflect population vs geographic coverage or different years. Do not quote a single precise figure without checking the specific POTRAZ quarterly report.
- **Data price:** Cable.co.uk's US$43.75/GB (2023) and POTRAZ's US$3.21/GB are irreconcilable; operator-tariff arithmetic (ZiG 0.166/MB, 1GB ≈ ZiG 170) and US$3.54/GB (Jan 2024) suggest single-digit US dollar-per-GB pricing at official rates, with the caveat of currency volatility and bundle pricing.
- **Power:** 2024 was objectively severe (ZETDC's own report: 282 days, 14 h/day average). 2025 claims of near-zero load shedding come largely from ZESA and state-aligned media and conflict with December 2025 reporting of up to 18-hour blackouts; treat power as improved but unreliable.
