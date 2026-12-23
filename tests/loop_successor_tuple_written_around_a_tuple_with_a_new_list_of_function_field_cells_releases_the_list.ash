// expect: 0;0;0;0;0;0;0;401 1;4;1;1;4;4;26;1304 5;17;2;14;17;17;79;1313 70;82;58;70;82;82;344;1313
// A loop's next state is a pair written around another pair, whose second part is a list a call has
// just built, of a type one constructor of which holds a function. The loop never learns the type of
// the inner pair's first part, so the pairs stay in the arena and keep the list by the reference it
// came with. Only a part of the outer pair was owned: every turn left its list. Covered: the state
// named by a let or written in the call, the inner pair two levels deep, the list handed on to the
// next state, dropped, kept for a second parameter, left out on a branch, accumulated, returned.
type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let recursive cells n acc =
    if n == 0
    then acc
    else
        cells(n - 1)(Name(Ashes.Text.fromInt(n)) :: acc)

let recursive sizes xs acc =
    match xs with
        | [] -> acc
        | x :: t -> sizes(t)(acc * 3 + weight(x))

let recursive written i n last sum =
    if i == n
    then sum
    else
        match last with
            | ((r, inner), other) -> written(i + 1)(n)(((r, cells(3)([])), inner))(sum + sizes(other)(0))

let recursive dropped i n last sum =
    if i == n
    then sum
    else
        match last with
            | ((r, inner), k) ->
                let w = ((r, cells(3)([])), k + 1)
                in dropped(i + 1)(n)(w)(sum + sizes(inner)(0))

let recursive deeper i n last sum =
    if i == n
    then sum
    else
        match last with
            | ((r, (inner, q)), other) ->
                let w = ((r, (cells(3)([]), inner)), q)
                in deeper(i + 1)(n)(w)(sum + sizes(other)(0))

let recursive branching i n last sum =
    if i == n
    then sum
    else
        match last with
            | ((r, inner), other) ->
                let w = ((r, cells(3)([])), inner)
                in
                    if i % 3 == 1
                    then branching(i + 1)(n)(last)(sum + sizes(inner)(0))
                    else branching(i + 1)(n)(w)(sum + sizes(other)(0))

let recursive shifted i n last keep sum =
    if i == n
    then sum + sizes(keep)(0)
    else
        match last with
            | ((r, inner), other) ->
                let w = ((r, cells(3)([])), cells(2)([]))
                in shifted(i + 1)(n)(w)(inner)(sum + sizes(keep)(0))

let recursive named i n last sum =
    if i == n
    then sum
    else
        match last with
            | (p, other) ->
                match p with
                    | (r, inner) ->
                        let w = ((r, cells(3)([])), cells(2)([]))
                        in named(i + 1)(n)(w)(sum + sizes(inner)(0))

let recursive collected i n last acc =
    if i == n
    then acc
    else
        match last with
            | ((r, inner), other) ->
                let w = ((r, cells(3)([])), inner)
                in collected(i + 1)(n)(w)(w :: acc)

let recursive all xs s =
    match xs with
        | [] -> s
        | ((r, a), b) :: t -> all(t)(s + sizes(a)(0) + sizes(b)(1))

let recursive returned i n last =
    if i == n
    then last
    else
        match last with
            | ((r, inner), other) ->
                let w = ((r, cells(3)([])), inner)
                in returned(i + 1)(n)(w)

let two x = (("z", cells(2)([])), cells(1)([]))

let ends out =
    match out with
        | ((r, a), b) -> sizes(a)(0) * 100 + sizes(b)(0)

let show n =
    Ashes.Text.fromInt(written(0)(n)(two(0))(0)) + ";" + Ashes.Text.fromInt(dropped(0)(n)((("z", cells(2)([])), 1))(0)) + ";" + Ashes.Text.fromInt(deeper(0)(n)((("z", (cells(2)([]), cells(1)([]))), cells(1)([])))(0)) + ";" + Ashes.Text.fromInt(branching(0)(n)(two(0))(0)) + ";" + Ashes.Text.fromInt(shifted(0)(n)(two(0))([])(0)) + ";" + Ashes.Text.fromInt(named(0)(n)(two(0))(0)) + ";" + Ashes.Text.fromInt(all(collected(0)(n)(two(0))([]))(0)) + ";" + Ashes.Text.fromInt(0
    |> two
    |> returned(0)(n)
    |> ends) + " "

Ashes.IO.print(show(0) + show(1) + show(2) + show(7))
