// expect: 6 12 14 2002 | 6 6 1004 6 | 4 4 1004 | 15150 20200 | 500
// `named` and `matched` add values of an open type and return a closure over the one their own call
// returned. The type of that result is open for good, so the call did not ask for the closure, and
// the counted copy the last level made was left behind on every call of the function. `matched`
// reads an owned string as well: its caller applies the closure at once and released it as a stage
// of the function, without what it held, which was every closure of the levels below. Depths of
// zero, one, two and a thousand; closures kept, called twice, and called after further allocations;
// a local function over a string of each round.
let make (n: Int) = Ashes.Text.fromInt(n) + "ab"

let suffix = make(7)

let recursive named (n: Int) =
    if n == 0
    then
        let double x = x + x
        in double
    else
        let below = named(n - 1)
        in
            let next x = below(x) + x
            in next

let recursive matched (n: Int) =
    if n == Ashes.Text.byteLength(suffix) - 3
    then
        let double x = x + x
        in double
    else
        match matched(n - 1) with
            | below ->
                let next x = below(x)
                in next

let recursive churn (i: Int) acc =
    if i <= 0
    then acc
    else churn(i - 1)(Ashes.Text.fromInt(i) :: acc)

let recursive local (i: Int) (depth: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let base = make(i)
        in
            let recursive levels (n: Int) =
                if n == 0
                then
                    let double x =
                        if Ashes.Text.byteLength(base) > 1
                        then x + x
                        else x
                    in double
                else
                    match levels(n - 1) with
                        | below ->
                            let next x = below(x) + x
                            in next
            in local(i - 1)(depth)(acc + levels(depth)(i))

let recursive rounds (i: Int) (acc: Int) =
    if i <= 0
    then acc
    else
        let kept = matched(i % 3)
        in rounds(i - 1)(acc + kept(1) + named(i % 3)(1))

let kept = matched(5)

let first = kept(2)

let spare =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let show n = Ashes.Text.fromInt(n)

Ashes.IO.print(show(named(0)(3)) + " " + show(named(1)(4)) + " " + show(named(5)(2)) + " " + show(named(1000)(2) - 2) + " | " + show(matched(0)(3)) + " " + show(matched(2)(3)) + " " + show(matched(1)(2) + spare) + " " + show(matched(1000)(2) + 2) + " | " + show(first) + " " + show(kept(2)) + " " + show(kept(2) + spare) + " | " + show(local(100)(1)(0)) + " " + show(local(100)(2)(0)) + " | " + show(rounds(100)(0)))
