# Expense pipeline

Reads expense claims and their PDF invoices and decides for each one: `APPROVED`, `REJECTED` or `MANUAL_REVIEW`, with a
short explanation.

## How to run

You need the .NET 10 SDK and a free Gemini API key from [aistudio.google.com/api-keys](https://aistudio.google.com/api-keys).

1. Create a `.env` file in the repository root (it is ignored by git):

   ```
   GEMINI_API_KEY=your-key
   ```

2. Run the pipeline. It takes about 4 minutes and writes `results.csv`:

   ```
   dotnet run --project src/ExpensePipeline
   ```

Tests need no key: `dotnet test`

## AI model

Gemini Flash-Lite (`gemini-flash-lite-latest`). It reads PDF files directly, returns structured JSON, and its free tier is
enough: one request per claim.

## How it arrives at results

**The AI reads and judges; the code decides.**

1. **Gemini** gets the PDF, the claim and the policy. It returns the amounts and line items, the category of each item, whether
   an item is alcohol or personal, and whether the business purpose is clear. It does not approve or reject.
2. **The code** checks the answer, finds duplicates and applies the limits from `data/policy.json`. The first match wins:

   | Decision | When |
   |---|---|
   | `MANUAL_REVIEW` | Duplicate, credit note, not in EUR, or amounts that do not add up |
   | `REJECTED` | Amount differs from the claim, alcohol, personal expense, over the meal or accommodation limit |
   | `MANUAL_REVIEW` | Purchase over 200 EUR, unclear purpose, or unknown number of nights |
   | `APPROVED` | Everything else |

This keeps the decisions consistent, testable and easy to explain. Limits apply to line items, so a 140 EUR hotel invoice
with a 110 EUR room, dinner and parking is within the limit of 120 EUR per night.

Requests are paced at 12 per minute. Temporary errors are retried up to 5 times; if a document still fails, its claim goes to
manual review and the run continues.

**Assumptions where the policy is open:**

- A proven violation is rejected; a doubt, such as the description "misc" or a taxi to a meeting at 3 a.m., goes to a person.
- One alcoholic or personal item rejects the whole claim.
- `amount_eur` is the amount on the document, not the claimed one.

## With more time

- Cache the answers, so that an interrupted run can continue.
- Save the extracted facts next to each result, to help the reviewer.
- Convert other currencies to EUR.

## Protecting against regressions

I would keep a golden set: these 40 claims with a category, amount and decision confirmed by a person. Every change to the
prompt or model would run against it several times, because answers can vary. Any new wrong approval would block the change,
and other differences would be reviewed by hand. The policy rules are already covered by unit tests.

---
