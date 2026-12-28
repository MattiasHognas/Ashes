// expect: used! 15 15 15 15 6 42 14 14 14 14 6 25 13 13 13 13 4 53 12 12 13 13 304 36 11 11 13 13 304 64 10 5 13 13 304 47 10 5 13 13 304 47 10 5 13 13 304 47 6
// A loop binds a pair or a cell over names matched out of its parameter and either hands it on
// or answers a number: read from the cell, or not, behind one let or two, at several exits. The
// cell gave its references back at every self call and at exits answering a list or a text, but
// not at one answering a number, so the last cell of every loop stayed behind.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type Box =
    | Box(Str, List(Str))
    | Empty

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let size pair =
    match pair with
        | (s, js) -> Ashes.Text.byteLength(s) * 10 + Ashes.Collection.List.length(js)

let boxSize b =
    match b with
        | Box(s, js) -> Ashes.Text.byteLength(s) + Ashes.Collection.List.length(js)
        | Empty -> 0

let recursive oneExit i n last =
    if i == n
    then size(last)
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    if i > 4
                    then size(w)
                    else oneExit(i + 1)(n)(w)
            | _ -> oneExit(i + 1)(n)(last)

let recursive countOnly i n last =
    if i == n
    then size(last)
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    if i > 4
                    then i
                    else countOnly(i + 1)(n)(w)
            | _ -> countOnly(i + 1)(n)(last)

let recursive severalExits i n last =
    if i == n
    then size(last)
    else
        match last with
            | (_s, h :: t) ->
                let w = (h, t)
                in
                    match t with
                        | [] -> size(w) + 1
                        | x :: _ ->
                            if x == "4"
                            then
                                if i > 1
                                then size(w)
                                else Ashes.Text.byteLength(h)
                            else severalExits(i + 1)(n)(w)
            | _ -> 7

let recursive twoLets i n last =
    if i == n
    then boxSize(last)
    else
        match last with
            | Box(_s, h :: t) ->
                let w = Box(h)(t)
                in
                    let v = Box(h + "y")(t)
                    in
                        if i > 2
                        then boxSize(w) * 100 + boxSize(v)
                        else
                            if i % 2 == 0
                            then twoLets(i + 1)(n)(w)
                            else twoLets(i + 1)(n)(v)
            | _ -> 7

let lengths pair =
    match pair with
        | (a, b) -> Ashes.Text.byteLength(a) * 10 + Ashes.Text.byteLength(b)

let recursive texts i n last =
    if i == n
    then lengths(last)
    else
        match last with
            | (a, b) ->
                let w = (b, a + "x")
                in
                    if i > 4
                    then lengths(w)
                    else texts(i + 1)(n)(w)

let recursive rounds k mine acc =
    if k == 0
    then acc
    else
        let start = (Ashes.Text.fromInt(k + 98), mine)
        in
            rounds(k - 1)(mine)(oneExit(0)(k)(start) :: countOnly(0)(k)(start) :: severalExits(0)(k)(start) :: severalExits(2)(k + 2)(start) :: twoLets(0)(k)(Box("abc")(mine)) :: texts(0)(k)((Ashes.Text.fromInt(k), Ashes.Text.fromInt(3456))) :: acc)

let recursive joined xs =
    match xs with
        | [] -> ""
        | x :: rest -> Ashes.Text.fromInt(x) + " " + joined(rest)

let mine = churn(6)([])

let answers = rounds(8)(mine)([])

Ashes.IO.print(usedThunk(Unit) + " " + joined(answers) + Ashes.Text.fromInt(Ashes.Collection.List.length(mine)))
