// expect: 3,b,;4 4 4 8;500 1000;1000
// A text a function built is handed to a constrained function as an argument before the last,
// and read again after the call. The result holds no text: a Unit, a constructor without fields,
// one with a number, a number. The first argument, the first and the second of three, two
// constraints, at the top level and 500 times in a loop.
import Ashes.Test
type Answer =
    | Same
    | Other

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive showAll (xs: List(Str)) =
    match xs with
        | [] -> ""
        | x :: rest -> x + "," + showAll(rest)

let textOf (n: Int) = showAll([num(n), "b"])

let between low x high =
    if x >= low
    then
        if x <= high
        then Same
        else Other
    else Other

let order x y =
    if x == y
    then Some(1)
    else None

let pairs a b x y =
    if a == b
    then
        if x == y
        then 2
        else 1
    else 0

let unit (n: Int) =
    (let t = textOf(n)
    in
        let _u = assertEqual(t)(num(n) + ",b,")
        in Ashes.Text.byteLength(t))

let three (n: Int) =
    (let low = textOf(n)
    in
        let x = textOf(n)
        in
            match between(low)(x)("a") with
                | Same -> Ashes.Text.byteLength(x)
                | Other -> Ashes.Text.byteLength(low + ""))

let option (n: Int) =
    (let t = textOf(n)
    in
        match order(t)(num(n) + ",b,") with
            | Some(k) -> Ashes.Text.byteLength(t) * k
            | None -> 0)

let two (n: Int) =
    (let t = textOf(n)
    in
        let s = textOf(n)
        in pairs(t)(s)(n)(3) + pairs(n)(n)(t)(s) + Ashes.Text.byteLength(t) + Ashes.Text.byteLength(s) - 4)

let recursive sum f (n: Int) (acc: Int) =
    if n == 0
    then acc
    else sum(f)(n - 1)(acc + f(3) / 4)

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let top = textOf(3)

let checked = assertEqual(top)("3,b,")

let checkedAgain = assertEqual(top)(num(3) + ",b,")

let sums =
    num(sum(unit)(200)(0) + sum(three)(100)(0) + sum(option)(200)(0)) + " " + num(sum(two)(500)(0))

let noise = churn(1000)([])

Ashes.IO.print(top + ";" + num(unit(3)) + " " + num(three(3)) + " " + num(option(3)) + " " + num(two(3)) + ";" + sums + ";" + num(noise))
