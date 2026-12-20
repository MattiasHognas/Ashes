// expect: item 1+x item 2+x item 3+x 1000
// A list literal of fresh strings handed to a map insert inside a loop is copied by the insert; the
// strings are released behind the copy and every stored value reads back intact after churn.
import Ashes.Collection.HashMap
type Item =
    | text: Str
    | position: Int

let itemText item =
    match item with
        | Item { text = text } -> text

let recursive build count acc =
    if count == 0
    then acc
    else build(count - 1)(Item(text = "item " + Ashes.Text.fromInt(count), position = count) :: acc)

let recursive groupDirect items grouped =
    match items with
        | [] -> grouped
        | item :: rest ->
            grouped
            |> Ashes.Collection.HashMap.set(Ashes.Text.fromInt(item.position))([itemText(item), "x"])
            |> groupDirect(rest)

let recursive churn count acc =
    if count == 0
    then acc
    else churn(count - 1)("churn " + Ashes.Text.fromInt(count) :: acc)

let direct =
    groupDirect(build(3)([]))(Ashes.Collection.HashMap.empty)

let noise = churn(1000)([])

let show m k =
    match Ashes.Collection.HashMap.get(k)(m) with
        | Some(xs) -> Ashes.Text.join("+")(xs)
        | None -> "missing"

Ashes.IO.print(show(direct)("1") + " " + show(direct)("2") + " " + show(direct)("3") + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)))
