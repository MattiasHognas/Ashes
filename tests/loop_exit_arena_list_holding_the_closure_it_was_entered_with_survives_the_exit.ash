// expect: t900|t900#t0|t0##t2|t2#/t900|t900#t901|t901##t903|t903#/t900|t900#t901|t901##t903|t903#/t900|t900#t901|t901#t902|t902#t903|t903#
// A loop copies the arena closure it is entered with onto the counted heap and releases the copy at
// its exit. A list of a closure type kept out of counted data stays in the arena and holds the
// parameter as it is: after no round, or rounds handing the parameter on unchanged, it holds the
// caller's closure and not the copy the exit released.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used")]

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let show v = v(Unit)

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100), mk(i + 200)]

let recursive fresh i n st =
    if i == n
    then
        let w =
            ([st, Unit
            |> st
            |> cl], i)
        in
            match w with
                | (a, b) ->
                    if b == 2
                    then []
                    else a
    else
        let a = mk(i)
        in fresh(i + 1)(n)(a)

let recursive handedOn i n st =
    if i == n
    then
        let w =
            ([st, let s = st(Unit)
            in
                given (u: Unit) -> s], i)
        in
            match w with
                | (a, b) ->
                    if b == 2
                    then []
                    else a
    else
        match mks(i) with
            | x :: _ ->
                handedOn(i + 1)(n)(let s = st(Unit)
                in
                    given (u: Unit) -> s)
            | [] -> handedOn(i + 1)(n)(st)

let recursive unchanged i n st =
    if i == n
    then
        let w =
            ([st, Unit
            |> st
            |> cl], i)
        in
            match w with
                | (a, b) ->
                    if b == 2
                    then []
                    else a
    else unchanged(i + 1)(n)(st)

let walkFresh n =
    900 + n
    |> mk
    |> fresh(0)(n)

let walkHandedOn n =
    900 + n
    |> mk
    |> handedOn(0)(n)

let walkUnchanged n =
    900 + n
    |> mk
    |> unchanged(0)(n)

let walkLate n =
    900 + n
    |> mk
    |> handedOn(3)(3 + n)

let showAll vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let recursive each walk i n acc =
    if i == n
    then acc
    else
        each(walk)(i + 1)(n)(acc + showAll(walk(i)) + "#")

Ashes.IO.print(each(walkFresh)(0)(4)("") + "/" + each(walkHandedOn)(0)(4)("") + "/" + each(walkUnchanged)(0)(4)("") + "/" + each(walkLate)(0)(4)(""))
