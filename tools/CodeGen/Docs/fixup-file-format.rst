=========================
GISharp Fixup File Format
=========================

General
=======

* Files in ``gir-fixup/`` are applied with ``_default.yml`` first, then the
  remaining files in ordinal order of their file names.

* Uses YAML markup, so normal YAML rules apply, e.g. ``#`` denotes comment, etc.
* The file consists of a sequence of commands (so each item in the sequence
  starts with ``-``).
* The command type is specified using a YAML local tag (so command types start
  with ``!``).
* Command parameters are given by a YAML mapping (``key    value`` pairs).
* Due to the nature of XPaths we have to use a namespace prefix always, even
  for the default namespace. Use the prefix ``gi:`` for elements in the default
  namespace, e.g. ``gi:repository/gi:namespace/gi:class[@name='SomeObject']``.
* Use the ``gs:`` namespace prefix for custom elements and attributes understood
  by the code generator (see below).
* Order matters. Commands are processed in the order they appear in the file.


Custom Elements and Attributes
==============================

Elements
--------

``<gs:static-class>``
    Description
        Instructs the code generator to create a ``static partial class``. The 
        ``static-class`` element can contain ``<gi:constant>`` and ``<gi:function>``
        child elements only. Useful to group top-level functions.

Attributes
----------

``gs:access-modifiers``
    Description
        Instructs the code generator to use the specified access modifiers. The
        default is ``public`` when this attribute is not present. 
    Values
        ``private``, ``protected``, ``internal``

``gs:inheritance-modifiers``
    Description
        Overrides default inheritance for classes or methods.
    Values
        ``abstract``, ``sealed``, ``virtual``, ``override``, ``new``

``gs:async``
    Description
        Indicates that a method or function is async.
    Values
        ``1`` (true), ``0`` (false)

``gs:async-finish``
    Description
        Names the finish function or method of an async function or method.
        The finish function is otherwise the one that the GIR names with the
        ``glib:finish-func`` attribute, else the one whose name is that of
        the async function with ``_finish`` in place of ``_async``. The
        generator replaces the value with the managed name of the finish
        function. It only applies to the functions that the generator takes
        as async: those whose name ends with ``_async`` or that have
        ``glib:finish-func`` (which a fixup can set instead), and that have a
        ``GAsyncReadyCallback`` parameter, unless ``gs:async`` is ``0`` or
        ``gs:pinvoke-only`` is set.
    Values
        The name or C identifier of a function or method of the same type.

``gs:custom-constructor``
    Description
        Specifies that a constructor should not be automatically generated. This
        is similar to ``gs:pinvoke-only`` but still generates a static method
        that the constructor can call.
    Values
        ``1`` (true), ``0`` (false)

``gs:custom-default-constructor``
    Description
        Prevents generation of the default constructor so that a custom
        implementation can be used instead.
    Values
        ``1`` (true), ``0`` (false)

``gs:default``
    Description
        Specifies the default value for a parameter. This is only valid for
        ``parameter`` elements.
    Values
        Any valid C# constant expression

``gs:hash-code``
    Description
        Indicates that a method fits the .NET GetHashCode() pattern (e.g. it will
        override object.GetHashCode()).
    Values
        ``1`` (true), ``0`` (false)

``gs:native-utf8``
    Description
        Keeps a UTF-8 string ``parameter``, ``instance-parameter`` or
        ``return-value`` as one of the native string types
        (``UnownedUtf8``, ``NullableUnownedUtf8`` or ``Utf8``) instead of
        ``string``. Useful for APIs that operate on native strings or that are
        called often enough that copying the string matters.
    Values
        ``1`` (true), ``0`` (false)

``gs:params``
    Description
        Indicates that a parameter is "params"
    Values
        ``1`` (true), ``0`` (false)

``gs:pinvoke-only``
    Description
        Instructs the code generator to only generate the pinvoke method for a
        ``function``/``method``/``constructor`` element. Useful when a function
        requires complex marshaling or just need to be called internally by
        something else.
    Values
        ``1`` (true), ``0`` (false)

``gs:check-valid``
    Description
        On a ``record`` that is a struct (a value type) that is not valid
        when it is ``default`` (e.g. ``GtkTextIter``, which GTK would
        dereference), that the generated code calls the static
        ``CheckValid(in T, string)`` of the struct (hand-written) before it
        passes one (if it has a value, for a nullable one), and before a
        method of one.
    Values
        ``1`` (true), ``0`` (false)

``gs:const``
    Description
        Says that a pointer ``parameter`` is const (or not, ``0``), which
        its ``c:type`` doesn't say (e.g. of a signal, which has none, or of
        a ``GtkTreeIter`` that the callee only reads), e.g. a struct that is
        ``in`` (not ``ref``). The parameters of a signal get it from the
        ones of its virtual method (the class handler), if it has one (by
        its ``gs:const``, else its ``c:type``), unless it is set on them.
    Values
        ``1`` (true), ``0`` (false)

``gs:to-string``
    Description
        Indicates that a method fits the .NET ToString() pattern (e.g. it will
        override object.ToString()).
    Values
        ``1`` (true), ``0`` (false)

``gs:keep-name``
    Description
        On a ``constant``: its managed name is its name in the GIR, which isn't
        changed to PascalCase, e.g. for names that differ only in their case
        as ``GDK_KEY_a`` and ``GDK_KEY_A``. (One that starts with a digit still
        gets a ``_`` before it.)
    Values
        ``1``, ``0`` (default)

``gs:string-array-overload``
    Description
        On a ``function``, ``method`` or ``constructor`` with a parameter that
        is an array of strings: not to generate the overload with a
        ``string[]``, as it is written by hand.
    Values
        ``1`` (default), ``0``

``gs:utf8-length``
    Description
        On a UTF-8 string ``parameter`` of a ``function``, ``method`` or
        ``constructor`` (or see below), the name of the parameter that is its length in
        bytes (e.g. ``len`` of ``gtk_text_buffer_insert()``), which the GIR
        doesn't say. The string is then UTF-8 bytes (``ReadOnlySpan<byte>``,
        which don't have to be null-terminated) whose length is passed for
        the caller, and an overload with a ``string`` is generated, if the
        method is public (a constructor always is), and not of a Try method,
        unless another member has its signature. Only for an in string
        (transfer none) that is not nullable and an in ``gint``, ``guint``,
        ``gssize`` or ``gsize`` length of only that string, neither with
        ``gs:default`` or ``gs:params``, and not of an async function (one with a
        ``GAsyncReadyCallback``, a ``glib:finish-func`` or an ``_async``
        name, unless ``gs:async`` is ``0``), else the fixup fails.
        Of a ``callback``, ``virtual-method`` or ``glib:signal``, which
        managed code implements, the string is a ``string`` that is read with
        the length (or up to the null for -1), and the length is not a
        parameter (when managed code calls one, e.g. the base of a virtual
        method, the length is the one of the UTF-8 bytes). (Mind that
        the overload with a ``string`` takes calls that went to another
        overload through an implicit conversion, e.g. to ``Filename``.)
    Values
        the name of the length parameter

``gs:resolve-only``
    Description
        Keeps a type only for resolving references to it (e.g. the types of
        parameters): it is not declared, and docs do not refer to it. So it
        must not be the type of anything in a managed signature (e.g. a
        callback is only ever a function pointer).
    Values
        ``1`` (true), ``0`` (false)

``gs:unusable``
    Description
        On a ``property`` that is added (``!add-element``) to a class which
        inherits it but where setting it is an error (e.g. ``child`` of
        ``AdwWindow``, which ends the program). The property hides the inherited
        one, also in the ``ConstructProperties``, and code that uses it doesn't
        compile.
    Values
        The text of the compiler error, e.g. ``Use Content.``

``gs:special-func``
    Description
        Indicates that a method performs a special function. These attributes
        are automatically added when a matching ``method`` element is found.
    Values
        ``ref``, ``unref``, ``copy``, ``free``, ``equal``, ``compare``


Commands
========

``!add-element``
    Parameters
        ``xml``
              An XML element (can include child elements)
        ``xpath``
              An XPath to an existing element
    Description
        Adds a new element using the XML snippet ``xml`` and adds it as a child
        of the element that matches the XPath ``xpath``.

``!change-attribute``
    Parameters
        ``name``
            The name of the attribute to change
        ``regex``
              A regular expression that will be matched to the existing attribute
              value
        ``replace``
              The new value for the attribute. This can contain ``$`` substitution
              elements
        ``xpath``
              An XPath to one or more elements to modify
    Description
        Replaces the attributes in all elements matching the XPath using the
        regular expression on the current value. If an attribute does not exist,
        it will be created and the regex will run on an empty string.

``!change-element``
    Parameters
        ``new-name``
              The new name for the element
        ``xpath``
              An XPath to one or more existing elements
    Description
        Replaces the name of the elements that match the XPath with the new name.
        When the first ``parameter`` of a callable is changed to
        ``instance-parameter``, the ``closure``, ``destroy`` and array
        ``length`` indices of the remaining parameters are adjusted
        automatically.

``!generate``
    Parameters
        ``names``
              A list of top-level GIR element names (as found in the ``name``
              or ``glib:name`` attribute of the children of ``<namespace>``)
    Description
        Allowlist of top-level elements to generate code for. When present,
        every other top-level element is implicitly set to
        ``introspectable="0"``. This is applied before all other commands, so
        it only depends on the names in the original GIR file, and other
        commands can still override ``introspectable`` afterwards. New API in
        newer versions of a library is not generated until it is added here.
        An empty list means nothing is generated. Names that do not exist in
        the GIR file are reported as warnings. If there are multiple
        ``!generate`` commands (in any of the files), their lists are combined.
        The ``create-fixup`` command creates a ``_default.yml`` with an empty
        list and all available names as comments.

``!move-element``
    Parameters
        ``xpath``
              An XPath to one or more existing elements
        ``new-parent-xpath``
              An XPath to an existing element
    Description
        Moves all elements that match the XPath and makes them children of the
        element that matches the new parent XPath.

``!set-attribute``
    Parameters
        ``name``
              The name of the attribute to set
        ``value``
              The new value for the attribute
        ``xpath``
              An XPath to one or more elements to modify
    Description
        Sets the attribute of the XPath elements to the given value. If the
        attribute does not exist, it will be created. Existing values will be
        overwritten.
