#!/bin/bash

set -e

API_URL="${API_URL:-http://localhost:8080}"
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
NC='\033[0m'

# Test counters
PASSED=0
FAILED=0

# Make temp files for response body and status
TEMP_BODY=$(mktemp)
TEMP_STATUS=$(mktemp)

cleanup() {
    rm -f "$TEMP_BODY" "$TEMP_STATUS"
}
trap cleanup EXIT

test_endpoint() {
    local method=$1
    local endpoint=$2
    local data=$3
    local expected_status=$4
    local description=$5
    local auth_token=$6

    local cmd="curl -s -w '%{http_code}' -X $method '$API_URL$endpoint' -o '$TEMP_BODY'"

    if [ -n "$data" ]; then
        cmd="$cmd -H 'Content-Type: application/json' -d '$data'"
    fi

    if [ -n "$auth_token" ]; then
        cmd="$cmd -H 'Authorization: Bearer $auth_token'"
    fi

    local status=$(eval $cmd)
    local body=$(cat "$TEMP_BODY")

    if [ "$status" = "$expected_status" ]; then
        echo -e "${GREEN}✓${NC} $description (HTTP $status)"
        ((PASSED++))
        if [ -n "$body" ]; then
            echo "  Response: $(echo "$body" | head -c 100)..."
        fi
    else
        echo -e "${RED}✗${NC} $description - Expected HTTP $expected_status, got $status"
        if [ -n "$body" ]; then
            echo "  Response: $body"
        fi
        ((FAILED++))
    fi

    echo ""
}

extract_json_field() {
    local json=$1
    local field=$2
    echo "$json" | grep -o "\"$field\":\"[^\"]*\"" | cut -d'"' -f4
}

extract_json_number() {
    local json=$1
    local field=$2
    echo "$json" | grep -o "\"$field\":[0-9]*" | cut -d':' -f2
}

echo -e "${YELLOW}=== SsuBench API Test Suite ===${NC}\n"

# Check if API is running
echo "Checking API availability..."
if ! curl -s -f "$API_URL/swagger/v1/swagger.json" > /dev/null; then
    echo -e "${RED}✗ API is not responding at $API_URL${NC}"
    exit 1
fi
echo -e "${GREEN}✓ API is running${NC}\n"

# =========================
# Auth Endpoints
# =========================
echo -e "${YELLOW}--- Auth Endpoints ---${NC}"

# Register user 1 (customer)
REGISTER_1_DATA='{"email":"user1@test.com","password":"Password123!","role":"customer"}'
test_endpoint "POST" "/auth/register" "$REGISTER_1_DATA" "200" "Register User 1 (customer)" ""

# Register user 2 (executor)
REGISTER_2_DATA='{"email":"user2@test.com","password":"Password123!","role":"executor"}'
test_endpoint "POST" "/auth/register" "$REGISTER_2_DATA" "200" "Register User 2 (executor)" ""

# Login user 1
LOGIN_DATA='{"email":"user1@test.com","password":"Password123!"}'
LOGIN_STATUS=$(curl -s -w '%{http_code}' -X POST "$API_URL/auth/login" \
    -H 'Content-Type: application/json' \
    -d "$LOGIN_DATA" -o "$TEMP_BODY")
LOGIN_RESPONSE=$(cat "$TEMP_BODY")
USER1_TOKEN=$(extract_json_field "$LOGIN_RESPONSE" "token")
if [ -n "$USER1_TOKEN" ]; then
    echo -e "${GREEN}✓${NC} Login User 1 - Token: ${USER1_TOKEN:0:20}..."
    ((PASSED++))
else
    echo -e "${RED}✗${NC} Login User 1 failed"
    ((FAILED++))
fi
echo ""

# Login user 2
LOGIN_2_STATUS=$(curl -s -w '%{http_code}' -X POST "$API_URL/auth/login" \
    -H 'Content-Type: application/json' \
    -d '{"email":"user2@test.com","password":"Password123!"}' -o "$TEMP_BODY")
LOGIN_2_RESPONSE=$(cat "$TEMP_BODY")
USER2_TOKEN=$(extract_json_field "$LOGIN_2_RESPONSE" "token")
if [ -n "$USER2_TOKEN" ]; then
    echo -e "${GREEN}✓${NC} Login User 2 - Token: ${USER2_TOKEN:0:20}..."
    ((PASSED++))
else
    echo -e "${RED}✗${NC} Login User 2 failed"
    ((FAILED++))
fi
echo ""

# =========================
# Task Endpoints
# =========================
echo -e "${YELLOW}--- Task Endpoints ---${NC}"

# List tasks (no auth required)
test_endpoint "GET" "/tasks?page=1&pageSize=10" "" "200" "List Tasks (public)" ""

# Create task
CREATE_TASK_DATA='{"title":"Test Task","description":"This is a test task","price":100}'
CREATE_TASK_STATUS=$(curl -s -w '%{http_code}' -X POST "$API_URL/tasks" \
    -H 'Content-Type: application/json' \
    -H "Authorization: Bearer $USER1_TOKEN" \
    -d "$CREATE_TASK_DATA" -o "$TEMP_BODY")
CREATE_TASK_BODY=$(cat "$TEMP_BODY")
TASK_ID=$(extract_json_number "$CREATE_TASK_BODY" "id")

if [ "$CREATE_TASK_STATUS" = "200" ] && [ -n "$TASK_ID" ]; then
    echo -e "${GREEN}✓${NC} Create Task - Task ID: $TASK_ID (HTTP $CREATE_TASK_STATUS)"
    ((PASSED++))
else
    echo -e "${RED}✗${NC} Create Task - Expected HTTP 200, got $CREATE_TASK_STATUS"
    echo "  Response: $CREATE_TASK_BODY"
    ((FAILED++))
fi
echo ""

# List bids for task
if [ -n "$TASK_ID" ]; then
    test_endpoint "GET" "/tasks/$TASK_ID/bids?page=1&pageSize=10" "" "200" "List Bids for Task" ""

    # Create bid (user 2)
    CREATE_BID_DATA='{"message":"I can do this task in 10 hours"}'
    CREATE_BID_STATUS=$(curl -s -w '%{http_code}' -X POST "$API_URL/tasks/$TASK_ID/bids" \
        -H 'Content-Type: application/json' \
        -H "Authorization: Bearer $USER2_TOKEN" \
        -d "$CREATE_BID_DATA" -o "$TEMP_BODY")
    CREATE_BID_BODY=$(cat "$TEMP_BODY")
    BID_ID=$(extract_json_number "$CREATE_BID_BODY" "id")

    if [ "$CREATE_BID_STATUS" = "200" ] && [ -n "$BID_ID" ]; then
        echo -e "${GREEN}✓${NC} Create Bid - Bid ID: $BID_ID (HTTP $CREATE_BID_STATUS)"
        ((PASSED++))
    else
        echo -e "${RED}✗${NC} Create Bid - Expected HTTP 200, got $CREATE_BID_STATUS"
        echo "  Response: $CREATE_BID_BODY"
        ((FAILED++))
    fi
    echo ""

    # Accept bid (user 1 accepts bid from user 2)
    if [ -n "$BID_ID" ]; then
        test_endpoint "POST" "/tasks/$TASK_ID/bids/$BID_ID/accept" "" "200" "Accept Bid" "$USER1_TOKEN"

        # Complete task (user 2 completes the work)
        test_endpoint "POST" "/tasks/$TASK_ID/complete" "" "200" "Complete Task" "$USER2_TOKEN"

        # Confirm completion (user 1 confirms)
        test_endpoint "POST" "/tasks/$TASK_ID/confirm" "" "200" "Confirm Task Completion" "$USER1_TOKEN"
    fi

    # Create another task for cancel test
    CREATE_TASK_2_STATUS=$(curl -s -w '%{http_code}' -X POST "$API_URL/tasks" \
        -H 'Content-Type: application/json' \
        -H "Authorization: Bearer $USER1_TOKEN" \
        -d "$CREATE_TASK_DATA" -o "$TEMP_BODY")
    CREATE_TASK_2_BODY=$(cat "$TEMP_BODY")
    TASK_2_ID=$(extract_json_number "$CREATE_TASK_2_BODY" "id")

    if [ -n "$TASK_2_ID" ]; then
        # Cancel task
        test_endpoint "POST" "/tasks/$TASK_2_ID/cancel" "" "200" "Cancel Task" "$USER1_TOKEN"
    fi
fi

# =========================
# Admin Endpoints
# =========================
echo -e "${YELLOW}--- Admin Endpoints (should fail without admin token) ---${NC}"

# These should fail because user1 and user2 don't have admin role
test_endpoint "GET" "/admin/users?page=1&pageSize=10" "" "403" "List Users (forbidden for non-admin)" "$USER1_TOKEN"

test_endpoint "GET" "/admin/payments?page=1&pageSize=10" "" "403" "List Payments (forbidden for non-admin)" "$USER1_TOKEN"

# =========================
# Error Cases
# =========================
echo -e "${YELLOW}--- Error Cases ---${NC}"

# Duplicate email
test_endpoint "POST" "/auth/register" "$REGISTER_1_DATA" "409" "Register duplicate email" ""

# Invalid credentials
test_endpoint "POST" "/auth/login" '{"email":"user1@test.com","password":"WrongPassword"}' "401" "Login with wrong password" ""

# Non-existent task
test_endpoint "GET" "/tasks/999999/bids" "" "404" "Get bids for non-existent task" ""

# Invalid pagination
test_endpoint "GET" "/tasks?page=0&pageSize=10" "" "400" "Invalid pagination (page=0)" ""

# Missing auth token
test_endpoint "POST" "/tasks" "$CREATE_TASK_DATA" "401" "Create task without auth" ""

# =========================
# Summary
# =========================
echo -e "${YELLOW}=== Test Summary ===${NC}"
echo -e "${GREEN}Passed: $PASSED${NC}"
echo -e "${RED}Failed: $FAILED${NC}"

if [ $FAILED -eq 0 ]; then
    echo -e "\n${GREEN}All tests passed!${NC}"
    exit 0
else
    echo -e "\n${RED}Some tests failed!${NC}"
    exit 1
fi
