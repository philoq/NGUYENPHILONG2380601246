const fs = require('fs');

const path = 'c:/DoAnCoSo/travel_planner_host_web/src/lib/api.ts';
let code = fs.readFileSync(path, 'utf8');

// 1. Add new imports
code = code.replace(/import Cookies from 'js-cookie'/, 'import Cookies from \'js-cookie\';\nimport axiosClient from \'./axiosClient\';\nimport { APP_COOKIES, API_ENDPOINTS } from \'@/constants/AppConstants\';');

// 2. Remove headers, multipartHeaders since axiosClient handles them
code = code.replace(/const headers = \(\)[\s\S]*?const multipartHeaders = \(\)[\s\S]*?\}\)/, '');

// 3. Refactor fetcher
code = code.replace(
  /export const fetcher = async \(url: string\) => \{[\s\S]*?return res\.json\(\)\s*\}/,
  `export const fetcher = async (url: string) => {\n  const res = await axiosClient.get(url)\n  return res.data\n}`
);

// 4. Replace token helpers to use APP_COOKIES
code = code.replace(/'mc_host_token'/g, "APP_COOKIES.TOKEN");
code = code.replace(/'mc_host_user_id'/g, "APP_COOKIES.USER_ID");
code = code.replace(/'mc_host_username'/g, "APP_COOKIES.USERNAME");
code = code.replace(/'mc_host_is_host'/g, "APP_COOKIES.IS_HOST");

// Replace fetch POST JSON
code = code.replace(/const res = await fetch\(`\$\{BASE_URL\}(.*?)`, \{\s*method: 'POST',\s*headers: .*?,\s*body: JSON\.stringify\((.*?)\),?\s*\}\)/g, 
  "const res = await axiosClient.post(`$1`, $2)");

// Replace fetch PUT JSON
code = code.replace(/const res = await fetch\(`\$\{BASE_URL\}(.*?)`, \{\s*method: 'PUT',\s*headers: .*?,\s*body: JSON\.stringify\((.*?)\),?\s*\}\)/g, 
  "const res = await axiosClient.put(`$1`, $2)");

// Replace fetch POST FormData (multipartHeaders)
code = code.replace(/const res = await fetch\(`\$\{BASE_URL\}(.*?)`, \{\s*method: 'POST',\s*headers: multipartHeaders\(\),\s*body: (.*?),?\s*\}\)/g, 
  "const res = await axiosClient.post(`$1`, $2, { headers: { 'Content-Type': 'multipart/form-data' } })");

// Replace fetch PUT FormData (multipartHeaders)
code = code.replace(/const res = await fetch\(`\$\{BASE_URL\}(.*?)`, \{\s*method: 'PUT',\s*headers: multipartHeaders\(\),\s*body: (.*?),?\s*\}\)/g, 
  "const res = await axiosClient.put(`$1`, $2, { headers: { 'Content-Type': 'multipart/form-data' } })");

// Replace fetch PATCH JSON/None
code = code.replace(/const res = await fetch\(`\$\{BASE_URL\}(.*?)`, \{\s*method: 'PATCH',\s*headers: .*?,\s*(?:body: JSON\.stringify\((.*?)\),?)?\s*\}\)/g, 
  "const res = await axiosClient.patch(`$1`, $2)");

// Replace fetch DELETE
code = code.replace(/const res = await fetch\(`\$\{BASE_URL\}(.*?)`, \{\s*method: 'DELETE',\s*headers: .*?,?\s*\}\)/g, 
  "const res = await axiosClient.delete(`$1`)");

// Replace fetch GET (headers: headers())
code = code.replace(/const res = await fetch\(`\$\{BASE_URL\}(.*?)`, \{\s*headers: headers\(\),?\s*\}\)/g, 
  "const res = await axiosClient.get(`$1`)");
code = code.replace(/const res = await fetch\(`\$\{BASE_URL\}(.*?)`\)/g, 
  "const res = await axiosClient.get(`$1`)");

// Clean up response checking (!res.ok) because axios throws automatically
code = code.replace(/if \(!res\.ok\) throw new Error\(data\.message \?\? .*?\)\n/g, "");
code = code.replace(/if \(!res\.ok\) throw new Error\(.*?\)\n/g, "");
code = code.replace(/const data = await res\.json\(\).*?\n/g, "");

// Fix await res.json() assignments
code = code.replace(/return res\.json\(\)/g, "return res.data");
code = code.replace(/return data/g, "return res.data");

fs.writeFileSync(path, code, 'utf8');
console.log('Refactored api.ts successfully');
