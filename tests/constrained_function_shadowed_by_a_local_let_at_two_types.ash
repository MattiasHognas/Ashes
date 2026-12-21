// expect: true false false true false false
let word flag =
    if flag
    then "true"
    else "false"

let same left right = left == right

let atAny value =
    (let same left right = left != right
    in same(value)(value))

let atInt unit =
    (let same left right = left != right
    in same(7)(7))

let atText unit =
    (let same left right = left != right
    in same("b")("b"))

Ashes.IO.print(
    word(same(7)(7)) + " " + word(atAny(7)) + " " + word(atInt(0)) + " " + word(same("b")("b")) + " " + word(atAny("b")) + " " + word(atText(0))
)
