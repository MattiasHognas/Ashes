// expect: 7:7:14:21:28:28
// A constructor over a text matched out of the loop's parameter, written beside a fresh counted
// list in a tuple: the tuple copies the constructor's cell and the text is given back every turn.
type R =
    | Name(Str)
    | Two(Str, List(Str))
    | Over(Maybe(Str))
    | Fn(Int -> Int)

let recursive cells n acc =
    if n == 0
    then acc
    else
        cells(n - 1)(Name(Ashes.Text.fromInt(n)) :: acc)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Two(s, js) -> Ashes.Text.byteLength(s) + Ashes.Collection.List.length(js)
        | Over(Some(s)) -> Ashes.Text.byteLength(s) + 2
        | Over(None) -> 0
        | Fn(f) -> f(0)

let recursive one i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, _) ->
                let w = (Name(r), cells(1)([]))
                in
                    one(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (_, b) -> Ashes.Collection.List.length(b)))

let recursive read i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, _) ->
                let w = (Name(r), cells(2)([]))
                in
                    read(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, _) -> weight(a)))

let recursive two i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, _) ->
                let w = (Two(r)(["x"]), cells(1)([]))
                in
                    two(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, _) -> weight(a)))

let recursive nested i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, _) ->
                let w = (Over(Some(r)), cells(1)([]))
                in
                    nested(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, _) -> weight(a)))

let recursive both i n last sum =
    if i == n
    then sum
    else
        match last with
            | (r, _) ->
                let w = (Two(r)([r, r]), Name(r), cells(1)([]))
                in
                    both(i + 1)(n)((r, cells(1)([])))(sum + (match w with
                        | (a, b, _) -> weight(a) + weight(b)))

let recursive kept i n last acc =
    if i == n
    then acc
    else
        match last with
            | (r, _) ->
                let w = (Two(r)([Ashes.Text.fromInt(i)]), cells(1)([]))
                in kept(i + 1)(n)((r, cells(1)([])))(w :: acc)

let recursive total xs sum =
    match xs with
        | [] -> sum
        | (a, b) :: t -> total(t)(sum + weight(a) + Ashes.Collection.List.length(b) * 2)

let start (k: Int) = (Ashes.Text.fromInt(k), cells(1)([]))

let show (k: Int) = Ashes.Text.fromInt(k)

Ashes.IO.print(show(one(0)(7)(start(9))(0)) + ":" + show(read(0)(7)(start(9))(0)) + ":" + show(two(0)(7)(start(9))(0)) + ":" + show(nested(0)(7)(start(9))(0)) + ":" + show(both(0)(7)(start(9))(0)) + ":" + show(total(kept(0)(7)(start(9))([]))(0)))
