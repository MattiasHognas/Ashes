// expect: 0 0 0 0 0 0 0 | 6 6 8 5 9 6 6 | 12 1008 16 11 17 12 1008
// A loop builds, in one argument of its self call, a cell whose fields are again cells over a let,
// and passes the let itself in another argument (`loop(Both(Cell(more))(Cell(more)))(more)`). The
// inner cells stored a borrow of the let; the copy of the outer cell copied them, took references
// of its own and released none, while each inner store was given one more: one string left behind
// for every inner cell at every round. Covered: two inner cells, one beside a closure, three
// levels, an inner cell over a fresh text or a second let beside them, a record of cells, and the
// same cell consed onto a list; 0, 2 and 1,000 rounds.
type Box =
    | Cell(Str)
    | Fn(Int -> Int)

type Two =
    | Both(Box, Box)
    | None2

type Deep =
    | Wrap(Two, Str)
    | Flat

type Pair =
    | left: Box
    | right: Box

let num (n: Int) = Ashes.Text.fromInt(n)

let size (t: Str) = Ashes.Text.length(t)

let held h =
    match h with
        | Cell(t) -> size(t)
        | Fn(f) -> f(1)

let both t =
    match t with
        | Both(a, b) -> held(a) + held(b)
        | None2 -> 0

let deep d =
    match d with
        | Wrap(t, s) -> both(t) + size(s)
        | Flat -> 0

let recursive nested i n view prev =
    if i == n
    then both(view) + size(prev)
    else
        let more = num(i) + "x"
        in
            nested(i + 1)(n)(Both(Cell(more))(Cell(more)))(more)

let recursive one i n view prev =
    if i == n
    then both(view) + size(prev)
    else
        let more = num(i) + "x"
        in
            one(i + 1)(n)(Both(Cell(more))(Fn(given (x) -> x + i)))(more)

let recursive three i n view prev =
    if i == n
    then deep(view) + size(prev)
    else
        let more = num(i) + "x"
        in
            three(i + 1)(n)(Wrap(Both(Cell(more))(Cell(more)))(more))(more)

let recursive mixed i n view prev =
    if i == n
    then both(view) + size(prev)
    else
        let more = num(i) + "x"
        in
            mixed(i + 1)(n)(i
            |> num
            |> Cell
            |> Both(Cell(more)))(more)

let recursive other i n view prev =
    if i == n
    then deep(view) + size(prev)
    else
        let more = num(i) + "x"
        in
            let side = num(i) + "yy"
            in
                other(i + 1)(n)(Wrap(Both(Cell(more))(Cell(side)))(more))(more)

let recursive rec i n view prev =
    if i == n
    then held(view.left) + held(view.right) + size(prev)
    else
        let more = num(i) + "x"
        in rec(i + 1)(n)(Pair(left = Cell(more), right = Cell(more)))(more)

let recursive listed i n view acc =
    if i == n
    then both(view) + Ashes.Collection.List.length(acc)
    else
        let more = num(i) + "x"
        in
            listed(i + 1)(n)(Both(Cell(more))(Cell(more)))(Both(Cell(more))(Cell(more)) :: acc)

let row n =
    num(nested(0)(n)(None2)("")) + " " + num(one(0)(n)(None2)("")) + " " + num(three(0)(n)(Flat)("")) + " " + num(mixed(0)(n)(None2)("")) + " " + num(other(0)(n)(Flat)("")) + " " + num(rec(0)(n)(Pair(left = Cell(""), right = Cell("")))("")) + " " + num(listed(0)(n)(None2)([]))

Ashes.IO.print(row(0) + " | " + row(2) + " | " + row(1000))
