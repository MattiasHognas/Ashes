// expect: t7;t16|t8;t17|t9;t18 t7;t16|t8;t17|t9;t18 t3;t12 t8;t17|t9;t18 t1;t10|t8;t17|t9;t18 t3;t12|t1;t10|t2;t11t4;t13|t5;t14|t1;t10|t2;t11 t1;t10|t2;t11|t3;t12 16 t5;t14|t8;t17|t9;t18
// A list of closures a call just made, consed onto a list of such lists: as an argument, bound at
// the top level and in a function, read back from the front, left out by a match, consed in the
// argument of a loop, onto a parameter, and inside another list. The cell is in the arena and
// releases nothing, so the function making it keeps the list and releases it.
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    [i
    |> tx
    |> cl, i + 9
    |> tx
    |> cl]

let show v =
    v
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(";")

let rows vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let first vs =
    match vs with
        | v :: _ -> v
        | [] -> []

let onto k h = mk(k) :: h

let inLoop k =
    (let recursive go i acc =
        if i == 0
        then acc
        else go(i - 1)(mk(i) :: acc)
    in
        []
        |> go(k)
        |> rows)

let inCall k =
    (let recursive go i n acc =
        if i == 0
        then n + Ashes.Text.byteLength(acc)
        else
            i
            |> mk
            |> show
            |> go(i - 1)(n + Ashes.Collection.List.length(mk(i) :: [mk(i + 1)]))
    in
        ""
        |> go(k)(0)
        |> Ashes.Text.fromInt)

let h = [mk(8), mk(9)]

let local k =
    (let own = [mk(k), mk(k + 1)]
    in rows(mk(k + 2) :: own) + rows(mk(k + 3) :: mk(k + 4) :: own))

let j = mk(7) :: h

let picked = first(mk(3) :: h)

let tail =
    match mk(4) :: h with
        | _ :: rest -> rest
        | [] -> []

let nested = (mk(5) :: h) :: []

Ashes.IO.print(rows(mk(7) :: h) + " " + rows(j) + " " + show(picked) + " " + rows(tail) + " " + rows(onto(1)(h)) + " " + local(1) + " " + inLoop(3) + " " + inCall(5) + " " + rows(first(nested)))
