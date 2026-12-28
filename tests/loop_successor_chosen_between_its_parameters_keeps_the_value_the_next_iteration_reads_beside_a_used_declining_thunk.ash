// expect: used! one-1|one-1|mix-1,mix-2,mix-3,mix-4,mix-5,mix-6 abcd-3 c2|c2|6 v3|u21,u22,t13,t14 g0xxx m22m22 49049 same one-1
// The declining helper is used: called once, its result printed before the rest.
let show (n: Int) = Ashes.Text.fromInt(n)

let recursive pick (value: Str) (other: Str) (n: Int) (seen: List(Str)) =
    if n == 0
    then value + "|" + other + "|" + Ashes.Text.join(",")(seen)
    else
        pick(if n % 2 == 0
        then value
        else other)(value)(n - 1)("mix-" + show(n) :: seen)

let recursive hold value (n: Int) (last: Str) =
    if n == 0
    then value
    else
        hold(match n % 3 with
            | 0 -> value
            | _ -> value)(n - 1)("new-" + show(n))

let recursive lists (xs: List(Str)) (ys: List(Str)) (n: Int) (made: List(List(Str))) =
    if n == 0
    then
        Ashes.Text.join("+")(xs) + "|" + Ashes.Text.join("+")(ys) + "|" + show(Ashes.Collection.List.length(made))
    else
        lists(if n % 2 == 0
        then xs
        else ys)(if n % 3 == 0
        then ys
        else xs)(n - 1)([show(n) + "-item", show(n)] :: made)

let recursive tails (xs: List(Str)) (n: Int) (seen: List(Str)) =
    if n == 0
    then Ashes.Text.join("+")(xs) + "|" + Ashes.Text.join(",")(seen)
    else
        match xs with
            | [] -> "none"
            | x :: rest ->
                tails(if n % 2 == 0
                then xs
                else rest)(n - 1)(x + show(n) :: seen)

let recursive grown (value: Str) (n: Int) (last: Str) =
    if n == 0
    then value
    else
        grown(if n % 2 == 0
        then value
        else value + "x")(n - 1)("tmp" + show(n))

let recursive pairs (p: (Str, Int)) (q: (Str, Int)) (n: Int) (last: Str) =
    if n == 0
    then
        match (p, q) with
            | ((a, i), (b, j)) -> a + show(i) + b + show(j)
    else
        pairs(if n % 2 == 0
        then p
        else q)(p)(n - 1)("pp-" + show(n))

let recursive closures (f: Int -> Int) (g: Int -> Int) (n: Int) (last: Str) =
    if n == 0
    then f(1) * 1000 + g(1)
    else
        closures(if n % 2 == 0
        then f
        else g)(f)(n - 1)("cc-" + show(n))

let adder (k: Int) =
    (let s = "ab" + show(k)
    in
        given (n) -> n + k + Ashes.Text.byteLength(s))

let recursive repeat value remaining =
    if remaining == 0
    then value == value
    else
        repeat(if remaining % 2 == 0
        then value
        else value)(remaining - 1)

let first = "one-" + show(1)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let kept = pick(first)("two-" + show(2))(6)([])

let held = hold("abcd-" + show(3))(9)("")

let same =
    if repeat("text" + show(5))(2000)
    then "same"
    else "changed"

Ashes.IO.print(usedThunk(Unit) + " " + kept + " " + held + " " + lists(["a" + show(1), "b"])(["c" + show(2)])(6)([]) + " " + tails(["t" + show(1), "u" + show(2), "v" + show(3)])(4)([]) + " " + grown("g" + show(0))(5)("") + " " + pairs(("k" + show(1), 1))(("m" + show(2), 2))(5)("") + " " + show(closures(adder(3))(adder(44))(5)("")) + " " + same + " " + first)
