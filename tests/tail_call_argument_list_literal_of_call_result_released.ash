// expect: item 1 item 2 | item 2
// A tail self-call argument passes a list literal of a fresh string to a call (`[textOf(item)] |> wrap(acc)`,
// `keep([textOf(item)])`): the call's result holds references of its own to what it keeps of the literal,
// so the literal's fresh head is owned by the iteration and released, as it is outside a loop.
import Ashes.IO
import Ashes.Text
type Item =
    | text: Str
    | position: Int

type Tree =
    | Leaf
    | Node(Tree, List(Str))

let textOf item =
    match item with
        | Item { text = text } -> text

let wrap t xs = Node(t)(xs)

let keep xs = xs

let recursive heads t =
    match t with
        | Leaf -> ""
        | Node(Leaf, x :: _) -> x
        | Node(l, x :: _) -> heads(l) + " " + x
        | Node(l, _) -> heads(l)

let recursive build items acc =
    match items with
        | [] -> acc
        | item :: rest ->
            [textOf(item)]
            |> wrap(acc)
            |> build(rest)

let recursive last items acc =
    match items with
        | [] -> acc
        | item :: rest ->
            [textOf(item)]
            |> keep
            |> last(rest)

let first xs =
    match xs with
        | x :: _ -> x
        | [] -> "none"

let items = [Item(text = "item " + Ashes.Text.fromInt(1), position = 1), Item(text = "item " + Ashes.Text.fromInt(2), position = 2)]

Ashes.IO.print(heads(build(items)(Leaf)) + " | " + first(last(items)([])))
