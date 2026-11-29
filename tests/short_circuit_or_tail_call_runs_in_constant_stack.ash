// expect: yes no
// The only self call is the right operand of `||`: a tail position, so a million-cell list is
// walked as a loop.

let recursive contains (name: Str) (xs: List(Str)) =
    match xs with
        | [] -> false
        | x :: rest -> x == name || contains(name)(rest)

let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)(Ashes.Text.fromInt(n) :: acc)

let items = build(1000000)([])

let word (flag: Bool) =
    if flag
    then "yes"
    else "no"

Ashes.IO.print(word(contains("999999")(items)) + " " + word(contains("x")(items)))
