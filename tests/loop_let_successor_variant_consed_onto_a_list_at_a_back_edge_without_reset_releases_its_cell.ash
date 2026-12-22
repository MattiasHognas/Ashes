// expect: empty/0/1000 a1/0/1000 a2/0/1000 a6/1/a7,1000 a8/1/a8,1000 a15/2/a15,a15,1000 114298
// A successor let's arena cell (Full(s) rebuilt from the loop parameter) consed onto a list at a
// back edge that cannot reset the arena: the list's copy takes references of its own and the
// arena cell's own reference to its child is released there; 0, 1, 2, 7, 8, 15 and 100,000
// iterations, the list read after 1,000 further allocations.
type Box(a) =
    | Empty
    | Full(a)

let show b =
    match b with
        | Empty -> "empty"
        | Full(s) -> s

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let recursive showAll xs acc =
    match xs with
        | [] -> acc
        | b :: rest -> showAll(rest)(acc + show(b) + ",")

let recursive loop n seen last =
    if n == 0
    then (last, seen)
    else
        let next =
            match last with
                | Empty -> Full("a" + Ashes.Text.fromInt(n))
                | Full(s) -> Full(s)
        in
            if n % 7 == 0
            then loop(n - 1)(next :: seen)(last)
            else loop(n - 1)(seen)(next)

let out k =
    match loop(k)([])(Empty) with
        | (b, seen) ->
            let junk = churn(1000)([])
            in
                show(b) + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(seen)) + "/" + showAll(seen)("") + Ashes.Text.fromInt(Ashes.Collection.List.length(junk))

Ashes.IO.print(out(0) + " " + out(1) + " " + out(2) + " " + out(7) + " " + out(8) + " " + out(15) + " " + Ashes.Text.fromInt(100000
|> out
|> Ashes.Text.length))
