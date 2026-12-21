package com.sleepenforcer.domain.update

/**
 * 零外部依賴純 Kotlin RFC 8259 JSON 解析器，專用於解析 GitHub Releases API 回應。
 *
 * 安全設計：
 * - 長度上限保護（預設 2 MB 字元）
 * - 巢狀深度上限保護（預設 32 層，杜絕惡意深度導致 StackOverflowError）
 * - 正確處理跳脫字元與 UTF-16 surrogate pairs（孤立代理碼安全替換為 U+FFFD）
 * - 嚴格驗證已知欄位型別，忽略並合法跳過未知額外欄位
 * - 絕不拋出未捕捉例外造成 App 閃退
 */
object GitHubReleaseJsonParser {

    private class JsonSyntaxException(message: String) : Exception(message)

    fun parseReleases(
        rawJson: String?,
        maxLengthChars: Int = UpdatePolicy.MAX_JSON_LENGTH_CHARS,
        maxDepth: Int = UpdatePolicy.MAX_JSON_DEPTH
    ): ReleaseParseResult {
        if (rawJson == null) {
            return ReleaseParseResult.Failure(
                UpdateErrorKind.InvalidResponse,
                "JSON payload is null"
            )
        }
        if (rawJson.length > maxLengthChars) {
            return ReleaseParseResult.Failure(
                UpdateErrorKind.InvalidResponse,
                "JSON payload exceeds max allowed length ($maxLengthChars)"
            )
        }
        if (rawJson.isBlank()) {
            return ReleaseParseResult.Failure(
                UpdateErrorKind.InvalidResponse,
                "JSON payload is blank"
            )
        }
        if (maxDepth < 1) {
            return ReleaseParseResult.Failure(
                UpdateErrorKind.InvalidResponse,
                "Invalid maxDepth: $maxDepth"
            )
        }

        return try {
            val reader = Reader(rawJson, maxDepth)
            reader.skipLeadingBomIfPresent()
            val releases = reader.parseRootReleaseArray()
            reader.skipWhitespace()
            if (!reader.isAtEnd()) {
                throw JsonSyntaxException("Unexpected trailing content at index ${reader.pos}")
            }
            ReleaseParseResult.Success(releases)
        } catch (e: JsonSyntaxException) {
            ReleaseParseResult.Failure(
                UpdateErrorKind.InvalidResponse,
                e.message ?: "Malformed JSON"
            )
        }
    }

    private class Reader(
        private val input: String,
        private val maxDepth: Int
    ) {
        var pos: Int = 0
            private set
        private var depth: Int = 0

        fun isAtEnd(): Boolean = pos >= input.length

        fun skipLeadingBomIfPresent() {
            if (pos < input.length && input[pos] == '\uFEFF') {
                pos++
            }
        }

        fun skipWhitespace() {
            while (pos < input.length) {
                when (input[pos]) {
                    ' ', '\t', '\r', '\n' -> pos++
                    else -> return
                }
            }
        }

        fun parseRootReleaseArray(): List<ReleaseInfo> {
            skipWhitespace()
            expect('[')
            enterContainer()
            val releases = ArrayList<ReleaseInfo>()
            skipWhitespace()
            if (peek() == ']') {
                pos++
                exitContainer()
                return releases
            }
            while (true) {
                skipWhitespace()
                releases.add(parseReleaseObject())
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or ']' in root array")) {
                    ',' -> continue
                    ']' -> {
                        exitContainer()
                        return releases
                    }
                    else -> throw JsonSyntaxException("Expected ',' or ']' at index ${pos - 1}, got '$ch'")
                }
            }
        }

        private fun parseReleaseObject(): ReleaseInfo {
            expect('{')
            enterContainer()

            var tagName = ""
            var name = ""
            var body = ""
            var draft = false
            var prerelease = false
            var htmlUrl = ""
            var assets: List<ReleaseAssetInfo> = emptyList()

            skipWhitespace()
            if (peek() == '}') {
                pos++
                exitContainer()
                return ReleaseInfo(tagName, name, body, draft, prerelease, htmlUrl, assets)
            }

            while (true) {
                skipWhitespace()
                val key = parseString()
                skipWhitespace()
                expect(':')
                skipWhitespace()
                when (key) {
                    "tag_name" -> tagName = parseNullableString("tag_name") ?: ""
                    "name" -> name = parseNullableString("name") ?: ""
                    "body" -> body = parseNullableString("body") ?: ""
                    "draft" -> draft = parseBoolean("draft")
                    "prerelease" -> prerelease = parseBoolean("prerelease")
                    "html_url" -> htmlUrl = parseNullableString("html_url") ?: ""
                    "assets" -> assets = parseNullableAssetsArray()
                    else -> skipValue()
                }
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or '}' in release object")) {
                    ',' -> continue
                    '}' -> {
                        exitContainer()
                        return ReleaseInfo(
                            tagName = tagName,
                            name = name,
                            body = body,
                            draft = draft,
                            prerelease = prerelease,
                            htmlUrl = htmlUrl,
                            assets = assets
                        )
                    }
                    else -> throw JsonSyntaxException("Expected ',' or '}' at index ${pos - 1}, got '$ch'")
                }
            }
        }

        private fun parseNullableAssetsArray(): List<ReleaseAssetInfo> {
            if (tryConsumeLiteral("null")) return emptyList()
            expect('[')
            enterContainer()
            val list = ArrayList<ReleaseAssetInfo>()
            skipWhitespace()
            if (peek() == ']') {
                pos++
                exitContainer()
                return list
            }
            while (true) {
                skipWhitespace()
                list.add(parseAssetObject())
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or ']' in assets array")) {
                    ',' -> continue
                    ']' -> {
                        exitContainer()
                        return list
                    }
                    else -> throw JsonSyntaxException("Expected ',' or ']' at index ${pos - 1}, got '$ch'")
                }
            }
        }

        private fun parseAssetObject(): ReleaseAssetInfo {
            expect('{')
            enterContainer()

            var name = ""
            var browserDownloadUrl = ""
            var size = 0L
            var digest: String? = null

            skipWhitespace()
            if (peek() == '}') {
                pos++
                exitContainer()
                return ReleaseAssetInfo(name, browserDownloadUrl, size, digest)
            }

            while (true) {
                skipWhitespace()
                val key = parseString()
                skipWhitespace()
                expect(':')
                skipWhitespace()
                when (key) {
                    "name" -> name = parseNullableString("asset.name") ?: ""
                    "browser_download_url" ->
                        browserDownloadUrl = parseNullableString("asset.browser_download_url") ?: ""
                    "size" -> size = parseNullableLong("asset.size") ?: 0L
                    "digest" -> digest = parseNullableString("asset.digest")
                    else -> skipValue()
                }
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or '}' in asset object")) {
                    ',' -> continue
                    '}' -> {
                        exitContainer()
                        return ReleaseAssetInfo(
                            name = name,
                            browserDownloadUrl = browserDownloadUrl,
                            size = size,
                            digest = digest
                        )
                    }
                    else -> throw JsonSyntaxException("Expected ',' or '}' at index ${pos - 1}, got '$ch'")
                }
            }
        }

        private fun parseNullableString(fieldName: String): String? {
            if (tryConsumeLiteral("null")) return null
            if (peek() != '"') {
                throw JsonSyntaxException("Expected string or null for '$fieldName' at index $pos")
            }
            return parseString()
        }

        private fun parseBoolean(fieldName: String): Boolean {
            if (tryConsumeLiteral("true")) return true
            if (tryConsumeLiteral("false")) return false
            throw JsonSyntaxException("Expected boolean for '$fieldName' at index $pos")
        }

        private fun parseNullableLong(fieldName: String): Long? {
            if (tryConsumeLiteral("null")) return null
            val raw = readJsonNumberRaw()
            // size 欄位僅接受純整數並防止 Long 溢位
            if (raw.contains('.') || raw.contains('e') || raw.contains('E')) {
                throw JsonSyntaxException("Expected integer for '$fieldName' at index $pos, got '$raw'")
            }
            return raw.toLongOrNull()
                ?: throw JsonSyntaxException("Integer overflow for '$fieldName': '$raw'")
        }

        private fun skipValue() {
            skipWhitespace()
            val ch = peek() ?: throw JsonSyntaxException("Unexpected end of JSON while reading value")
            when (ch) {
                '"' -> parseString()
                '{' -> skipObject()
                '[' -> skipArray()
                't' -> if (!tryConsumeLiteral("true")) throw JsonSyntaxException("Invalid literal at index $pos")
                'f' -> if (!tryConsumeLiteral("false")) throw JsonSyntaxException("Invalid literal at index $pos")
                'n' -> if (!tryConsumeLiteral("null")) throw JsonSyntaxException("Invalid literal at index $pos")
                '-', in '0'..'9' -> readJsonNumberRaw()
                else -> throw JsonSyntaxException("Unexpected character '$ch' at index $pos")
            }
        }

        private fun skipObject() {
            expect('{')
            enterContainer()
            skipWhitespace()
            if (peek() == '}') {
                pos++
                exitContainer()
                return
            }
            while (true) {
                skipWhitespace()
                parseString()
                skipWhitespace()
                expect(':')
                skipWhitespace()
                skipValue()
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or '}' in object")) {
                    ',' -> continue
                    '}' -> {
                        exitContainer()
                        return
                    }
                    else -> throw JsonSyntaxException("Expected ',' or '}' at index ${pos - 1}, got '$ch'")
                }
            }
        }

        private fun skipArray() {
            expect('[')
            enterContainer()
            skipWhitespace()
            if (peek() == ']') {
                pos++
                exitContainer()
                return
            }
            while (true) {
                skipWhitespace()
                skipValue()
                skipWhitespace()
                when (val ch = nextCharOrThrow("Expected ',' or ']' in array")) {
                    ',' -> continue
                    ']' -> {
                        exitContainer()
                        return
                    }
                    else -> throw JsonSyntaxException("Expected ',' or ']' at index ${pos - 1}, got '$ch'")
                }
            }
        }

        private fun parseString(): String {
            expect('"')
            val sb = StringBuilder()
            while (pos < input.length) {
                val ch = input[pos++]
                when {
                    ch == '"' -> return sb.toString()
                    ch == '\\' -> {
                        val esc = nextCharOrThrow("Unterminated escape sequence in string")
                        when (esc) {
                            '"' -> sb.append('"')
                            '\\' -> sb.append('\\')
                            '/' -> sb.append('/')
                            'b' -> sb.append('\b')
                            'f' -> sb.append('\u000C')
                            'n' -> sb.append('\n')
                            'r' -> sb.append('\r')
                            't' -> sb.append('\t')
                            'u' -> appendUnicodeEscape(sb)
                            else -> throw JsonSyntaxException("Invalid escape character '\\$esc' at index ${pos - 1}")
                        }
                    }
                    ch.code < 0x20 ->
                        throw JsonSyntaxException("Unescaped control character in string at index ${pos - 1}")
                    else -> sb.append(ch)
                }
            }
            throw JsonSyntaxException("Unterminated JSON string")
        }

        private fun appendUnicodeEscape(sb: StringBuilder) {
            val firstUnit = readHex4().toChar()
            if (firstUnit.isHighSurrogate()) {
                // 若緊接合法的 \uXXXX 低代理碼則組合成完整 UTF-16 surrogate pair；否則安全替換為 U+FFFD
                if (pos + 6 <= input.length && input[pos] == '\\' && input[pos + 1] == 'u') {
                    val savedPos = pos
                    pos += 2
                    val secondUnit = readHex4().toChar()
                    if (secondUnit.isLowSurrogate()) {
                        sb.append(firstUnit)
                        sb.append(secondUnit)
                        return
                    }
                    pos = savedPos
                }
                sb.append('\uFFFD')
            } else if (firstUnit.isLowSurrogate()) {
                sb.append('\uFFFD')
            } else {
                sb.append(firstUnit)
            }
        }

        private fun readHex4(): Int {
            if (pos + 4 > input.length) {
                throw JsonSyntaxException("Truncated \\uXXXX escape at index $pos")
            }
            var value = 0
            for (i in 0 until 4) {
                val ch = input[pos++]
                val digit = hexDigit(ch)
                if (digit < 0) {
                    throw JsonSyntaxException("Invalid hex digit '$ch' in \\uXXXX escape at index ${pos - 1}")
                }
                value = (value shl 4) or digit
            }
            return value
        }

        private fun hexDigit(ch: Char): Int = when (ch) {
            in '0'..'9' -> ch - '0'
            in 'a'..'f' -> 10 + (ch - 'a')
            in 'A'..'F' -> 10 + (ch - 'A')
            else -> -1
        }

        private fun readJsonNumberRaw(): String {
            val start = pos
            if (peek() == '-') pos++

            val firstDigit = peek()
                ?: throw JsonSyntaxException("Incomplete number at index $pos")
            when {
                firstDigit == '0' -> pos++
                firstDigit in '1'..'9' -> {
                    pos++
                    while (isAsciiDigit(peek())) pos++
                }
                else -> throw JsonSyntaxException("Invalid number start '$firstDigit' at index $pos")
            }

            if (peek() == '.') {
                pos++
                if (!isAsciiDigit(peek())) {
                    throw JsonSyntaxException("Expected digit after decimal point at index $pos")
                }
                while (isAsciiDigit(peek())) pos++
            }

            val expChar = peek()
            if (expChar == 'e' || expChar == 'E') {
                pos++
                val sign = peek()
                if (sign == '+' || sign == '-') pos++
                if (!isAsciiDigit(peek())) {
                    throw JsonSyntaxException("Expected digit in exponent at index $pos")
                }
                while (isAsciiDigit(peek())) pos++
            }

            return input.substring(start, pos)
        }

        private fun isAsciiDigit(ch: Char?): Boolean = ch != null && ch in '0'..'9'

        private fun tryConsumeLiteral(literal: String): Boolean {
            if (!input.startsWith(literal, startIndex = pos)) return false
            pos += literal.length
            return true
        }

        private fun enterContainer() {
            depth++
            if (depth > maxDepth) {
                throw JsonSyntaxException("JSON nesting depth exceeded maximum limit ($maxDepth)")
            }
        }

        private fun exitContainer() {
            depth--
        }

        private fun expect(expected: Char) {
            val actual = nextCharOrThrow("Expected '$expected' at index $pos")
            if (actual != expected) {
                throw JsonSyntaxException("Expected '$expected' at index ${pos - 1}, got '$actual'")
            }
        }

        private fun nextCharOrThrow(message: String): Char {
            if (pos >= input.length) throw JsonSyntaxException(message)
            return input[pos++]
        }

        private fun peek(): Char? = if (pos < input.length) input[pos] else null
    }
}
