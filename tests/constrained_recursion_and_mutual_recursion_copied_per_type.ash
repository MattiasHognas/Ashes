// expect: 10 6.5 abc|.2.6.10|.xx.zz|.7x7x.z7z7 1000
// Constrained recursion and mutual recursion used at several types; a list built from parts of fresh strings stays readable after other allocations
let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + x)

let recursive evens xs =
    match xs with
        | [] -> []
        | x :: rest -> x + x :: odds(rest)
and odds xs =
    match xs with
        | [] -> []
        | _ :: rest -> evens(rest)

let recursive joinInts xs =
    match xs with
        | [] -> ""
        | x :: rest -> "." + Ashes.Text.fromInt(x) + joinInts(rest)

let recursive joinStrs xs =
    match xs with
        | [] -> ""
        | x :: rest -> "." + x + joinStrs(rest)

let kept = evens([Ashes.Text.fromInt(7) + "x", "y", "z" + Ashes.Text.fromInt(7)])

let recursive noise (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else noise(n - 1)(Ashes.Text.fromInt(n) + "zzzzzzzzzzzzzzzz" :: acc)

let spent = noise(1000)([])

Ashes.IO.print(Ashes.Text.fromInt(total([1, 2, 3, 4])(0)) + " " + Ashes.Text.fromFloat(total([1.5, 2.0, 3.0])(0.0)) + " " + total(["a", "b", "c"])("") + "|" + joinInts(evens([1, 2, 3, 4, 5])) + "|" + joinStrs(evens(["x", "y", "z"])) + "|" + joinStrs(kept) + " " + Ashes.Text.fromInt(spent))
