#!/usr/bin/env bash
# Seeds a running Ledger API with a realistic month of demo data.
# Usage: scripts/seed-demo.sh [base-url]   (default http://localhost:8080)
set -euo pipefail

BASE="${1:-http://localhost:8080}"
MONTH="${MONTH:-$(date +%Y-%m)}"

post() {
  curl -fsS -X POST "$BASE$1" -H 'Content-Type: application/json' -d "$2" | sed -E 's/.*"id":([0-9]+).*/\1/'
}

echo "Seeding $BASE for $MONTH ..."
main=$(post /api/accounts '{"name":"Main account","type":"Checking","currency":"EUR","openingBalance":1500}')
card=$(post /api/accounts '{"name":"Credit card","type":"CreditCard","currency":"EUR","openingBalance":0}')

salary=$(post /api/categories '{"name":"Salary","kind":"Income","color":"#16a34a"}')
rent=$(post /api/categories '{"name":"Rent","kind":"Expense","color":"#64748b"}')
groceries=$(post /api/categories '{"name":"Groceries","kind":"Expense","color":"#22c55e"}')
dining=$(post /api/categories '{"name":"Dining out","kind":"Expense","color":"#f97316"}')
transport=$(post /api/categories '{"name":"Transport","kind":"Expense","color":"#3b82f6"}')

tx() { post /api/transactions "{\"accountId\":$1,\"categoryId\":$2,\"type\":\"$3\",\"amount\":$4,\"date\":\"$MONTH-$5\",\"description\":\"$6\"}" > /dev/null; }
tx "$main" "$salary"    Income  3200    01 "Monthly salary"
tx "$main" "$rent"      Expense 1150    01 "Rent"
tx "$card" "$groceries" Expense 86.40   02 "Weekly shop"
tx "$card" "$dining"    Expense 42.50   03 "Pizza night"
tx "$main" "$transport" Expense 49      04 "Monthly transit pass"
tx "$card" "$groceries" Expense 112.15  09 "Weekly shop"
tx "$card" "$dining"    Expense 68.90   12 "Birthday dinner"
tx "$card" "$groceries" Expense 74.30   16 "Weekly shop"
tx "$card" "$dining"    Expense 31.20   18 "Lunch with team"

post /api/budgets "{\"categoryId\":$groceries,\"month\":\"$MONTH\",\"limit\":300}" > /dev/null
post /api/budgets "{\"categoryId\":$dining,\"month\":\"$MONTH\",\"limit\":120}" > /dev/null
post /api/budgets "{\"categoryId\":$transport,\"month\":\"$MONTH\",\"limit\":60}" > /dev/null

echo "Done. Try: curl $BASE/api/budgets/alerts?month=$MONTH"
