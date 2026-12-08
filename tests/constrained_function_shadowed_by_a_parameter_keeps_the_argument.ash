// expect: false true false true
let word flag = if flag then "true" else "false"

let same left right = left == right

let withParameter same value = same(value)(value)

let differ left right = left != right

let atText same value = same(value)(value)

Ashes.IO.print(
    word(withParameter(differ)(42))
    + " "
    + word(same(42)(42))
    + " "
    + word(atText(differ)("a"))
    + " "
    + word(same("a")("a"))
)
