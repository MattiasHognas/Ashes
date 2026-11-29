// expect: n26:27 n22:23 n18:19 n14:15 n10:11 n6:7 n2:3 | n25 n21 n17 n13 n9 n5 n1
// A loop pops records off a stack placed on the reference-counted heap and hands each popped head to
// a function that keeps it in its result (a record holding it, a list cell on top of it). The
// results outlive the back edge that releases the popped cell and are read after the loop.
type Fact =
    | name: Str
    | value: Int

type Box =
    | held: Fact
    | count: Int

let fact (name: Str) (value: Int) = Fact(name = name, value = value)

let wrap (item: Fact) (count: Int) = Box(held = item, count = count)

let wrapList (item: Fact) (rest: List(Fact)) = item :: rest

let recursive fold (step: Int) (facts: List(Fact)) (boxes: List(Box)) (kept: List(Fact)) =
    if step >= 30
    then (boxes, kept)
    else
        match step % 4 with
            | 1 | 2 -> fold(step + 1)(fact("n" + Ashes.Text.fromInt(step))(step) :: facts)(boxes)(kept)
            | 3 ->
                match facts with
                    | [] -> fold(step + 1)(facts)(boxes)(kept)
                    | first :: rest -> fold(step + 1)(rest)(wrap(first)(step) :: boxes)(kept)
            | _ ->
                match facts with
                    | [] -> fold(step + 1)(facts)(boxes)(kept)
                    | first :: rest ->
                        kept
                        |> wrapList(first)
                        |> fold(step + 1)(rest)(boxes)

let recursive showBoxes (boxes: List(Box)) =
    match boxes with
        | [] -> ""
        | Box { held = Fact { name = n }, count = c } :: rest -> n + ":" + Ashes.Text.fromInt(c) + " " + showBoxes(rest)

let recursive showFacts (facts: List(Fact)) =
    match facts with
        | [] -> ""
        | Fact { name = n } :: rest -> n + " " + showFacts(rest)

match fold(0)([])([])([]) with
    | (boxes, kept) -> Ashes.IO.print(showBoxes(boxes) + "| " + showFacts(kept))
