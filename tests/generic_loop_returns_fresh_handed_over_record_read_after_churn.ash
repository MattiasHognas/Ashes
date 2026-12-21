// expect: a7|s1s2s3 1000
// A generic loop handed a fresh record returns it through a callee that keeps it in a variant; the result is read after 1,000 further allocations.
type R =
    | label: Str
    | items: List(Str)

let recursive mk n acc =
    if n == 0
    then acc
    else mk(n - 1)("s" + Ashes.Text.fromInt(n) :: acc)

let some x = Some(x)

let recursive loop n x =
    if n == 0
    then x
    else
        match some(x) with
            | Some(y) -> loop(n - 1)(y)
            | None -> x

let recursive join xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x)

let fresh n = R(label = "a" + Ashes.Text.fromInt(n), items = mk(3)([]))

let r =
    7
    |> fresh
    |> loop(100)

let junk = mk(1000)([])

Ashes.IO.print(r.label + "|" + join(r.items)("") + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
