// expect: v=1 v=false v="x"
let label : Str -> a -> Str requires {Show(a)} =
    given (prefix) ->
        given (value) -> prefix + Ashes.Trait.Show.show(value)

let tag = label("v=")

Ashes.IO.print(tag(1) + " " + tag(false) + " " + label("v=")("x"))
