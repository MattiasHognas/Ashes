// expect: ok 3,b,3,b, yes;4 4 4;2892 2892 1392;1000
// A caller hands a text it built to a constrained function whose result holds no text: a Unit, a
// constructor without fields and one with a number, as the first argument and as the last, both
// arguments built, and at the top level. The text is read again after the call, and every call of
// 500 in a loop releases its texts.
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

let compare x y =
    if x == y
    then Same
    else Other

let order x y =
    if x == y
    then Some(1)
    else None

let larger x y =
    if x >= y
    then x
    else y

let last (n: Int) =
    (let t = textOf(n)
    in
        let _u = assertEqual(num(n) + ",b,")(t)
        in Ashes.Text.byteLength(t))

let first (n: Int) =
    (let t = textOf(n)
    in
        match compare(t)("3,b,") with
            | Same -> Ashes.Text.byteLength(t)
            | Other -> Ashes.Text.byteLength(t + ""))

let two (n: Int) =
    (let t = textOf(n)
    in
        let s = textOf(n)
        in
            match order(t)(s) with
                | Some(k) -> Ashes.Text.byteLength(s) * k
                | None -> 0)

let recursive sum f (n: Int) (acc: Int) =
    if n == 0
    then acc
    else sum(f)(n - 1)(acc + f(n))

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let top = textOf(3)

let checkedLast = assertEqual("3,b,")(top)

let checkedFirst = assertEqual(top)("3,b,")

let answer =
    match compare("3,b,")(top) with
        | Same -> "yes"
        | Other -> "no"

let sums =
    num(sum(last)(500)(0)) + " " + num(sum(first)(500)(0)) + " " + num(sum(two)(250)(0))

let noise = churn(1000)([])

Ashes.IO.print("ok " + larger("3,a,")(top) + top + " " + answer + ";" + num(last(3)) + " " + num(first(3)) + " " + num(two(3)) + ";" + sums + ";" + num(noise))
