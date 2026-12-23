// expect: match 0=0 1=6 2=12 1000=9786 100000=1377790 if 0=0 1=6 2=12 1000=9786 nested 0=0 1=6 2=12 1000=9786 element 0=0 1=6 2=12 1000=9786 pair 0=0 1=6 2=12 1000=9786 written 0=0 1=12 2=24 1000=19572 cell 0=0 1=6 2=12 1000=9786 tags 0=0 1=2 2=7 1000=4226 after=6000
type Held =
    | Held(Int -> Int, Str)

type Cell =
    | Cell(Held, Int)

type Tag =
    | Empty
    | One(Str, Int)
    | Two(Str, Str)

let grow (s: Str) =
    given (x: Int) -> x + Ashes.Text.byteLength(s)

let make (n: Int) = (grow(Ashes.Text.fromInt(n) + "q"), Ashes.Text.fromInt(n) + "ab")

let texts (n: Int) = (Ashes.Text.fromInt(n) + "q", Ashes.Text.fromInt(n) + "ab")

let recursive fill (n: Int) (acc: List((Int -> Int, Str))) =
    if n <= 0
    then acc
    else fill(n - 1)(make(n + 100000) :: acc)

let recursive digits (xs: List((Int -> Int, Str))) (acc: Int) =
    match xs with
        | [] -> acc
        | (_, s) :: rest -> digits(rest)(acc + Ashes.Text.byteLength(s) - 2)

let use h =
    match h with
        | Held(f, s) -> f(1) + Ashes.Text.byteLength(s)

let size t =
    match t with
        | Empty -> 0
        | One(s, _) -> Ashes.Text.byteLength(s)
        | Two(a, b) -> Ashes.Text.byteLength(a) + Ashes.Text.byteLength(b)

let recursive matched (i: Int) (acc: List(Held)) =
    if i <= 0
    then acc
    else
        matched(i - 1)((match make(i) with
            | (f, s) -> Held(f)(s)) :: acc)

let recursive chosen (i: Int) (acc: List(Held)) =
    if i <= 0
    then acc
    else
        chosen(i - 1)((match make(i) with
            | (f, s) ->
                if i > 5
                then Held(f)(s)
                else Held(f)("abc")) :: acc)

let recursive nested (i: Int) (acc: List(Held)) =
    if i <= 0
    then acc
    else
        nested(i - 1)((match make(i) with
            | (f, s) ->
                match make(i) with
                    | (g, t) ->
                        if i > 5
                        then Held(f)(t)
                        else Held(g)(s)) :: acc)

let recursive element (i: Int) (acc: List((Held, Int))) =
    if i <= 0
    then acc
    else
        element(i - 1)((match make(i) with
            | (f, s) -> Held(f)(s), i) :: acc)

let recursive paired (i: Int) (acc: List((Held, Int))) =
    if i <= 0
    then acc
    else
        paired(i - 1)((match make(i) with
            | (f, s) ->
                if i > 5
                then (Held(f)(s), i)
                else (Held(f)("abc"), i)) :: acc)

let recursive written (i: Int) (acc: List((Held, Int))) =
    if i <= 0
    then acc
    else
        match make(i) with
            | (f, s) -> written(i - 1)((Held(f)(s), i) :: (Held(f)(s), f(i)) :: acc)

let recursive celled (i: Int) (acc: List(Cell)) =
    if i <= 0
    then acc
    else
        celled(i - 1)(Cell(match make(i) with
            | (f, s) -> Held(f)(s))(i) :: acc)

let recursive tagged (i: Int) (acc: List(Tag)) =
    if i <= 0
    then acc
    else
        tagged(i - 1)((match texts(i) with
            | (a, b) ->
                if i % 3 == 0
                then Empty
                else
                    if i % 3 == 1
                    then One(a)(i)
                    else Two(a)(b)) :: acc)

let recursive sum (xs: List(Held)) (acc: Int) =
    match xs with
        | [] -> acc
        | h :: rest -> sum(rest)(acc + use(h))

let recursive sumPairs (xs: List((Held, Int))) (acc: Int) =
    match xs with
        | [] -> acc
        | (h, _) :: rest -> sumPairs(rest)(acc + use(h))

let recursive sumCells (xs: List(Cell)) (acc: Int) =
    match xs with
        | [] -> acc
        | Cell(h, _) :: rest -> sumCells(rest)(acc + use(h))

let recursive sumTags (xs: List(Tag)) (acc: Int) =
    match xs with
        | [] -> acc
        | t :: rest -> sumTags(rest)(acc + size(t))

let show (n: Int) = Ashes.Text.fromInt(n)

let report (name: Str) (none: Int) (one: Int) (two: Int) (many: Int) = name + " 0=" + show(none) + " 1=" + show(one) + " 2=" + show(two) + " 1000=" + show(many)

let ofMatch (n: Int) =
    sum(matched(n)([]))(0)

let ofIf (n: Int) =
    sum(chosen(n)([]))(0)

let ofNested (n: Int) =
    sum(nested(n)([]))(0)

let ofElement (n: Int) =
    sumPairs(element(n)([]))(0)

let ofPair (n: Int) =
    sumPairs(paired(n)([]))(0)

let ofWritten (n: Int) =
    sumPairs(written(n)([]))(0)

let ofCell (n: Int) =
    sumCells(celled(n)([]))(0)

let ofTags (n: Int) =
    sumTags(tagged(n)([]))(0)

let heads (u: Int) =
    report("match")(ofMatch(0))(ofMatch(1))(ofMatch(2))(ofMatch(1000)) + " 100000=" + show(ofMatch(100000)) + " " + report("if")(ofIf(0))(ofIf(1))(ofIf(2))(ofIf(1000)) + " " + report("nested")(ofNested(0))(ofNested(1))(ofNested(2))(ofNested(1000))

let tuples (u: Int) =
    report("element")(ofElement(0))(ofElement(1))(ofElement(2))(ofElement(1000)) + " " + report("pair")(ofPair(0))(ofPair(1))(ofPair(2))(ofPair(1000)) + " " + report("written")(ofWritten(0))(ofWritten(1))(ofWritten(2))(ofWritten(1000))

let others (u: Int) =
    report("cell")(ofCell(0))(ofCell(1))(ofCell(2))(ofCell(1000)) + " " + report("tags")(ofTags(0))(ofTags(1))(ofTags(2))(ofTags(1000))

Ashes.IO.print(heads(0) + " " + tuples(0) + " " + others(0) + " after=" + show(digits(fill(1000)([]))(0)))
